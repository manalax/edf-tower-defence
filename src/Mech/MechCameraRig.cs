namespace Bulwark.Mech;

using Godot;

public enum MechCameraMode
{
    ThirdPerson,
    FirstPerson,
}

/// <summary>
/// Local pilot cameras (F1.3, GDD §4). Presentation only: reads the local <see cref="MechAim"/> and
/// the mech's interpolated transform; never writes sim state.
/// <list type="bullet">
/// <item><b>Third person</b>: over-the-shoulder, wide FOV. A sphere sweep against terrain and static
/// world (done here in _Process rather than with SpringArm3D, which updates on the physics tick and
/// would lag/jitter) pulls the camera in so it never clips into geometry.</item>
/// <item><b>First person</b>: camera on the body's head-camera point; the own head visual is
/// culled (render layer 2). No cockpit model.</item>
/// </list>
/// <c>camera_toggle</c> switches instantly (no blend).
/// </summary>
public partial class MechCameraRig : Node3D
{
    /// <summary>Render layer for parts of the own mech hidden in first person (layer 2).</summary>
    public const uint OwnMechFirstPersonHiddenLayer = 1u << 1;

    [Export] public NodePath MechPath { get; set; } = new();
    [Export] public NodePath InputPath { get; set; } = new();
    [Export] public MechCameraMode Mode { get; set; } = MechCameraMode.ThirdPerson;

    [ExportGroup("Third person")]
    [Export] public float PivotHeight { get; set; } = 4.2f;
    [Export] public float ShoulderOffset { get; set; } = 1.8f;
    [Export] public float Distance { get; set; } = 7.5f;
    [Export] public float CollisionRadius { get; set; } = 0.4f;
    [Export] public float ThirdPersonFov { get; set; } = 80f;

    /// <summary>How far the crosshair raycast reaches, m.</summary>
    [Export] public float AimRange { get; set; } = 600f;

    [ExportGroup("First person")]
    [Export] public float FirstPersonFov { get; set; } = 70f;

    private MechController? _mech;
    private LocalMechInput? _input;
    private Camera3D _camera = null!;
    private SphereShape3D _sweepShape = null!;
    private PhysicsShapeQueryParameters3D _query = null!;

    public Camera3D Camera => _camera;

    /// <summary>World point under the screen centre from the last update (what weapons converge on).</summary>
    public Vector3 AimPoint { get; private set; }

    private PhysicsRayQueryParameters3D? _aimQuery;

    /// <summary>Third-person pivot (shoulder point) used for the last frame; for tests/debug.</summary>
    public Vector3 LastPivot { get; private set; }

    public override void _Ready()
    {
        // Driven every rendered frame from already-interpolated transforms: no physics interpolation.
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        TopLevel = true;

        _mech = GetNodeOrNull<MechController>(MechPath);
        _input = GetNodeOrNull<LocalMechInput>(InputPath);

        _camera = new Camera3D { Name = "Camera", Current = true, Near = 0.1f, Far = 2000f };
        _camera.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        AddChild(_camera);

        _sweepShape = new SphereShape3D { Radius = CollisionRadius };
        _query = new PhysicsShapeQueryParameters3D
        {
            Shape = _sweepShape,
            CollisionMask = MechController.LayerTerrain | MechController.LayerStaticWorld,
        };
        ApplyMode();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event.IsActionPressed("camera_toggle") && !Bulwark.Core.Bootstrap.CommandViewActive)
        {
            Toggle();
            GetViewport().SetInputAsHandled();
        }
    }

    public void Toggle()
    {
        Mode = Mode == MechCameraMode.ThirdPerson ? MechCameraMode.FirstPerson : MechCameraMode.ThirdPerson;
        ApplyMode();
        UpdateCamera(); // instant: the very next rendered frame already uses the new view
    }

    public override void _Process(double delta)
    {
        if (_mech is not null && !IsInstanceValid(_mech)) _mech = null; // the mech left (freed): stop following
        UpdateCamera();
        UpdateAimPoint();
    }

    /// <summary>
    /// Raycasts from the camera through the screen centre (terrain + static world) and hands the hit
    /// (or the far point) to the local input as the aim point. One ray per frame.
    /// </summary>
    public void UpdateAimPoint()
    {
        if (_camera is null || !IsInsideTree()) return;
        var origin = _camera.GlobalPosition;
        var far = origin + -_camera.GlobalBasis.Z * AimRange;
        _aimQuery ??= new PhysicsRayQueryParameters3D { CollisionMask = MechController.LayerTerrain | MechController.LayerStaticWorld };
        _aimQuery.From = origin;
        _aimQuery.To = far;
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(_aimQuery);
        AimPoint = hit.Count > 0 ? hit["position"].AsVector3() : far;
        if (_input is not null) _input.AimPoint = AimPoint;
    }

    /// <summary>Positions the camera for the current mode. Public so tests can force an update.</summary>
    public void UpdateCamera()
    {
        if (_mech is null || _camera is null) return;
        float yaw = _input?.Aim.Yaw ?? _mech.BodyYaw;
        float pitch = _input?.Aim.Pitch ?? 0f;
        var aimBasis = Basis.FromEuler(new Vector3(pitch, yaw, 0f));

        if (Mode == MechCameraMode.FirstPerson)
        {
            var head = _mech.HeadCamera;
            var origin = head is not null
                ? head.GetGlobalTransformInterpolated().Origin
                : _mech.GetGlobalTransformInterpolated().Origin + Vector3.Up * PivotHeight;
            GlobalTransform = new Transform3D(aimBasis, origin);
            _camera.Transform = Transform3D.Identity;
            return;
        }

        var space = GetWorld3D().DirectSpaceState;
        var bodyOrigin = _mech.GetGlobalTransformInterpolated().Origin;
        var neck = bodyOrigin + Vector3.Up * PivotHeight;
        var yawRight = Basis.FromEuler(new Vector3(0f, yaw, 0f)).X;

        // Shoulder pivot, pulled in if the mech hugs a wall on that side.
        var pivot = Sweep(space, neck, neck + yawRight * ShoulderOffset);
        // Boom out behind along the aim, pulled in on collision.
        var desired = pivot + aimBasis.Z * Distance;
        var cameraPos = Sweep(space, pivot, desired);

        LastPivot = pivot;
        GlobalTransform = new Transform3D(aimBasis, cameraPos);
        _camera.Transform = Transform3D.Identity;
    }

    private Vector3 Sweep(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to)
    {
        _query.Transform = new Transform3D(Basis.Identity, from);
        _query.Motion = to - from;
        var result = space.CastMotion(_query);
        float safe = result.Length > 0 ? result[0] : 1f;
        return from + (to - from) * safe;
    }

    private void ApplyMode()
    {
        if (_camera is null) return;
        if (Mode == MechCameraMode.FirstPerson)
        {
            _camera.Fov = FirstPersonFov;
            _camera.CullMask = 0xFFFFF & ~OwnMechFirstPersonHiddenLayer;
        }
        else
        {
            _camera.Fov = ThirdPersonFov;
            _camera.CullMask = 0xFFFFF;
        }
    }
}
