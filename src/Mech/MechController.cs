namespace Bulwark.Mech;

using Bulwark.Core;
using Bulwark.Net;
using Godot;

/// <summary>
/// Host-side mech body (F1.1). Receives validated intent from <see cref="Commands.MechCommands"/>,
/// steps the pure <see cref="MechMotor"/> each physics frame and moves with Jolt via MoveAndSlide.
/// Never reads input devices: the local pilot's input arrives as commands like everyone else's.
/// </summary>
public partial class MechController : CharacterBody3D, IMechInputSink
{
    public const uint LayerTerrain = 1u << 0;
    public const uint LayerStaticWorld = 1u << 1;
    public const uint LayerMechs = 1u << 2;

    /// <summary>The peer piloting this mech.</summary>
    [Export] public int PeerId { get; set; } = PeerIds.Host;

    private MechMotorState _state;
    private MechIntent _intent;
    private bool _jumpRequested;
    private MechRegistry? _registry;
    private DebugStat? _speedStat;
    private DebugStat? _yawRateStat;
    private DebugStat? _groundedStat;

    /// <summary>TEMPORARY hard-coded assembly (F1.4 replaces it with MechAssembly-derived stats).</summary>
    public MechMovementStats Stats { get; set; } = MechMovementStats.Default;

    public float BodyYaw => _state.BodyYaw;

    public Vector3 MotorVelocity => _state.Velocity;

    /// <summary>Body yaw change during the last physics step, rad (debug/test stat).</summary>
    public float LastYawStep { get; private set; }

    /// <summary>The marker the first-person camera sits on (GDD §4).</summary>
    public Node3D? HeadCamera => GetNodeOrNull<Node3D>("HeadCamera");

    public override void _Ready()
    {
        CollisionLayer = LayerMechs;
        CollisionMask = LayerTerrain | LayerStaticWorld;
        FloorMaxAngle = Stats.MaxSlope;
        FloorSnapLength = 0.6f;
        FloorStopOnSlope = true;
        _state.BodyYaw = MechMotor.WrapAngle(Rotation.Y);
        _intent.AimYaw = _state.BodyYaw;

        if (Bootstrap.Services.TryGet(out _registry))
            _registry.Register(PeerId, this);
        if (Bootstrap.Services.TryGet<DebugStats>(out var stats))
        {
            string category = $"Mech p{PeerId}";
            _speedStat = stats.GetOrAdd(category, "speed m/s", "0.0");
            _yawRateStat = stats.GetOrAdd(category, "yaw °/s", "0");
            _groundedStat = stats.GetOrAdd(category, "grounded");
        }
    }

    public override void _ExitTree()
    {
        _registry?.Unregister(PeerId, this);
        if (Bootstrap.Services.TryGet<DebugStats>(out var stats))
            stats.RemoveCategory($"Mech p{PeerId}");
    }

    public void SetIntent(in MechIntent intent)
    {
        _intent = intent;
        _jumpRequested |= intent.Jump;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        bool grounded = IsOnFloor();
        var intent = _intent;
        intent.Jump = _jumpRequested && grounded;
        if (intent.Jump) _jumpRequested = false;
        else if (!grounded) _jumpRequested = false; // no buffered jumps from mid-air presses

        float before = _state.BodyYaw;
        MechMotor.Step(ref _state, intent, Stats, grounded, dt);
        LastYawStep = MechMotor.AngleDelta(before, _state.BodyYaw);

        Velocity = _state.Velocity;
        MoveAndSlide();
        _state.Velocity = Velocity; // keep collision response (walls stop you, landing zeroes vy)
        Rotation = new Vector3(0f, _state.BodyYaw, 0f);

        if (_speedStat is not null)
        {
            _speedStat.Value = new Vector2(Velocity.X, Velocity.Z).Length();
            _yawRateStat!.Value = Mathf.RadToDeg(LastYawStep) / dt;
            _groundedStat!.Value = IsOnFloor() ? 1 : 0;
        }
    }

    /// <summary>Teleports the mech (spawning, tests). Clears velocity.</summary>
    public void Place(Vector3 position, float yaw)
    {
        GlobalPosition = position;
        _state = new MechMotorState { BodyYaw = MechMotor.WrapAngle(yaw) };
        _intent = new MechIntent { AimYaw = _state.BodyYaw };
        _jumpRequested = false;
        Rotation = new Vector3(0f, _state.BodyYaw, 0f);
        ResetPhysicsInterpolation();
    }
}
