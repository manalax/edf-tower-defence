namespace Bulwark.Mech;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Data;
using Bulwark.Net;
using Bulwark.Sim.Projectiles;
using Godot;

/// <summary>
/// Host-side mech body (F1.1). Receives validated intent from <see cref="Commands.MechCommands"/>,
/// steps the pure <see cref="MechMotor"/> each physics frame and moves with Jolt via MoveAndSlide.
/// Never reads input devices: the local pilot's input arrives as commands like everyone else's.
/// <para>Its stats come from its parts (F1.4): the exported part IDs are assembled through the
/// <see cref="DefCatalog"/>. A loadout that can't launch (unknown part, overweight, bad slot) leaves
/// the mech inert and unregistered, so the host rejects its pilot's commands.</para>
/// </summary>
public partial class MechController : CharacterBody3D, IMechInputSink, IWeaponHost
{
    public const uint LayerTerrain = 1u << 0;
    public const uint LayerStaticWorld = 1u << 1;
    public const uint LayerMechs = 1u << 2;

    /// <summary>Right-arm muzzle relative to the mech origin, facing −Z (left arm is mirrored in X).</summary>
    public static readonly Vector3 RightArmMuzzleOffset = new(1.3f, 2.6f, -0.8f);

    /// <summary>The peer piloting this mech.</summary>
    [Export] public int PeerId { get; set; } = PeerIds.Host;

    [ExportGroup("Loadout (part IDs)")]
    [Export] public string LegsId { get; set; } = MechLoadout.Default.LegsId;
    [Export] public string BodyId { get; set; } = MechLoadout.Default.BodyId;
    [Export] public string RightArmId { get; set; } = MechLoadout.Default.RightArmId ?? "";
    [Export] public string LeftArmId { get; set; } = MechLoadout.Default.LeftArmId ?? "";
    [Export] public string ShoulderId { get; set; } = MechLoadout.Default.ShoulderId ?? "";

    private MechMotorState _state;
    private MechEnergy _energy;
    private MechIntent _intent;
    private bool _jumpRequested;
    private bool _quickBoostRequested;
    private MechRegistry? _registry;
    private DebugStat? _speedStat;
    private DebugStat? _yawRateStat;
    private DebugStat? _groundedStat;
    private DebugStat? _energyStat;
    private DebugStat? _energyPctStat;
    private DebugStat? _redlineStat;
    private DebugStat? _boostingStat;
    private DebugStat? _loadStat;
    private DebugStat? _weightFactorStat;

    /// <summary>Movement stats derived from the assembly (reference defaults only without a catalog).</summary>
    public MechMovementStats Stats { get; private set; } = MechMovementStats.Default;

    /// <summary>Energy stats derived from the body (reference defaults only without a catalog).</summary>
    public MechEnergyStats EnergyStats { get; private set; } = MechEnergyStats.Default;

    /// <summary>The assembled mech, or null if no catalog was available.</summary>
    public MechAssembly? Assembly { get; private set; }

    /// <summary>False if the loadout can't launch (unknown part, overweight, wrong slot).</summary>
    public bool Launched { get; private set; } = true;

    /// <summary>Why the loadout can't launch (empty when launched).</summary>
    public IReadOnlyList<string> LaunchProblems => _launchProblems;

    private readonly List<string> _launchProblems = new();
    private MechWeapons? _weapons;

    public Vector3 WorldPosition => GlobalPosition;

    /// <summary>Shots fired by this mech's weapons since launch.</summary>
    public long ShotsFired => _weapons?.ShotsFired ?? 0;

    public MechLoadout Loadout => new(LegsId, BodyId, NullIfEmpty(RightArmId), NullIfEmpty(LeftArmId), NullIfEmpty(ShoulderId));

    /// <summary>Current energy pool (host state; read-only for HUD/overlay).</summary>
    public MechEnergy Energy => _energy;

    /// <summary>Hold-boost was active during the last physics step.</summary>
    public bool IsBoosting => _state.Boosting;

    public float BodyYaw => _state.BodyYaw;

    public Vector3 MotorVelocity => _state.Velocity;

    /// <summary>Body yaw change during the last physics step, rad (debug/test stat).</summary>
    public float LastYawStep { get; private set; }

    /// <summary>The marker the first-person camera sits on (GDD §4).</summary>
    public Node3D? HeadCamera => GetNodeOrNull<Node3D>("HeadCamera");

    public override void _Ready()
    {
        if (Bootstrap.Services.TryGet<DefCatalog>(out var catalog))
            ApplyLoadout(catalog);
        if (!Launched)
        {
            GD.PushError($"Mech '{Name}' cannot launch: {string.Join(" ", _launchProblems)}");
            ProcessMode = ProcessModeEnum.Disabled;
            return;
        }

        CollisionLayer = LayerMechs;
        CollisionMask = LayerTerrain | LayerStaticWorld;
        FloorMaxAngle = Stats.MaxSlope;
        FloorSnapLength = 0.6f;
        FloorStopOnSlope = true;
        _state.BodyYaw = MechMotor.WrapAngle(Rotation.Y);
        _intent.AimYaw = _state.BodyYaw;
        _energy = MechEnergy.Full(EnergyStats);

        if (Bootstrap.Services.TryGet(out _registry))
            _registry.Register(PeerId, this);
        if (Bootstrap.Services.TryGet<DebugStats>(out var stats))
        {
            string category = $"Mech p{PeerId}";
            _speedStat = stats.GetOrAdd(category, "speed m/s", "0.0");
            _yawRateStat = stats.GetOrAdd(category, "yaw °/s", "0");
            _groundedStat = stats.GetOrAdd(category, "grounded");
            _energyStat = stats.GetOrAdd(category, "energy", "0");
            _energyPctStat = stats.GetOrAdd(category, "energy %", "0");
            _redlineStat = stats.GetOrAdd(category, "redlined");
            _boostingStat = stats.GetOrAdd(category, "boosting");
            _loadStat = stats.GetOrAdd(category, "load %", "0");
            _weightFactorStat = stats.GetOrAdd(category, "weight factor", "0.00");
            if (Assembly is not null)
            {
                _loadStat.Value = Assembly.LoadRatio * 100f;
                _weightFactorStat.Value = Assembly.WeightFactor;
            }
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
        _quickBoostRequested |= intent.QuickBoost;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        bool grounded = IsOnFloor();
        var intent = _intent;
        intent.Jump = _jumpRequested && grounded;
        if (intent.Jump) _jumpRequested = false;
        else if (!grounded) _jumpRequested = false; // no buffered jumps from mid-air presses
        intent.QuickBoost = _quickBoostRequested; // dashes work on the ground and in the air
        _quickBoostRequested = false;

        float before = _state.BodyYaw;
        MechMotor.Step(ref _state, ref _energy, intent, Stats, EnergyStats, grounded, dt);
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
            _energyStat!.Value = _energy.Current;
            _energyPctStat!.Value = _energy.Fraction(EnergyStats) * 100f;
            _redlineStat!.Value = _energy.Redlined ? 1 : 0;
            _boostingStat!.Value = _state.Boosting ? 1 : 0;
        }
    }

    private void ApplyLoadout(DefCatalog catalog)
    {
        _launchProblems.Clear();
        try
        {
            Assembly = catalog.Assemble(Loadout);
        }
        catch (KeyNotFoundException e)
        {
            _launchProblems.Add(e.Message);
            Launched = false;
            return;
        }
        foreach (var problem in Assembly.Problems) _launchProblems.Add(problem.Detail);
        Launched = Assembly.CanLaunch;
        Stats = Assembly.Movement;
        EnergyStats = Assembly.Energy;
        _weapons = new MechWeapons(Assembly.RightArm, Assembly.LeftArm);
        if (HeadCamera is { } head) head.Position = Assembly.Body.HeadCameraOffset;
    }

    /// <summary>Host weapons step (MechWeaponsSystem, tick order +50).</summary>
    public void StepWeapons(float dt, ProjectilePool pool)
    {
        if (_weapons is null || !Launched) return;
        var basis = Basis.FromEuler(new Vector3(0f, _state.BodyYaw, 0f));
        var right = RightArmMuzzleOffset;
        var left = new Vector3(-right.X, right.Y, right.Z);
        var input = new WeaponFireInput
        {
            FireRight = _intent.FireRight,
            FireLeft = _intent.FireLeft,
            AimPoint = _intent.AimPoint,
            AimForward = Basis.FromEuler(new Vector3(_intent.AimPitch, _intent.AimYaw, 0f)) * Vector3.Forward,
            RightMuzzle = GlobalPosition + basis * right,
            LeftMuzzle = GlobalPosition + basis * left,
        };
        _weapons.Step(input, dt, pool, PeerId);
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

    // ---- GDScript-facing accessors (HUD, F1.8). MechEnergy is a C# struct GDScript can't read. ----

    public float GetEnergy() => _energy.Current;

    public float GetEnergyCapacity() => EnergyStats.Capacity;

    public float GetEnergyFraction() => _energy.Fraction(EnergyStats);

    public float GetRedlineRecoverFraction() => EnergyStats.RedlineRecoverFraction;

    public bool IsRedlined() => _energy.Redlined;

    // Assembly figures for GDScript UI (HUD now, Garage in F7.4); C# records aren't visible to GDScript.

    public float GetLoadWeight() => Assembly?.LoadWeight ?? 0f;

    public float GetLoadCapacity() => Assembly?.Legs.LoadCapacity ?? 0f;

    public float GetWeightFactor() => Assembly?.WeightFactor ?? 1f;

    public float GetTopSpeed() => Stats.MaxSpeed;

    public float GetTurnRateDegrees() => Mathf.RadToDeg(Stats.TurnRate);

    public bool CanJump() => Stats.JumpVelocity > 0f;

    /// <summary>Teleports the mech (spawning, tests). Clears velocity.</summary>
    public void Place(Vector3 position, float yaw)
    {
        GlobalPosition = position;
        _state = new MechMotorState { BodyYaw = MechMotor.WrapAngle(yaw) };
        _intent = new MechIntent { AimYaw = _state.BodyYaw };
        _jumpRequested = false;
        _quickBoostRequested = false;
        _energy = MechEnergy.Full(EnergyStats);
        Rotation = new Vector3(0f, _state.BodyYaw, 0f);
        ResetPhysicsInterpolation();
    }
}
