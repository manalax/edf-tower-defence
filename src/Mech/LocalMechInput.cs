namespace Bulwark.Mech;

using Bulwark.Core;
using Bulwark.Mech.Commands;
using Bulwark.Net.Commands;
using Godot;

/// <summary>
/// Client-side input for the local pilot. Reads keyboard/mouse and gamepad through named input
/// actions (rebindable later, F9.3), updates the local <see cref="Aim"/> every frame (so the camera
/// responds instantly), and once per sim tick sends a <see cref="PlayerInputCommand"/> to the host.
/// It never touches the mech directly.
/// <para>Registered on the GameClock at <see cref="TickOrder"/>, before <see cref="CommandPump"/>,
/// so over loopback the host applies the command in the same tick.</para>
/// </summary>
public partial class LocalMechInput : Node, ISimTickable
{
    public const int TickOrder = -2000;

    /// <summary>The mech this pilot controls (for the aim-lead clamp and stats).</summary>
    [Export] public NodePath MechPath { get; set; } = new();

    /// <summary>Radians of yaw/pitch per pixel of mouse motion.</summary>
    [Export] public float MouseSensitivity { get; set; } = 0.0025f;

    /// <summary>Max look speed with the right stick fully deflected, rad/s.</summary>
    [Export] public float StickLookSpeed { get; set; } = 3.0f;

    [Export] public bool InvertY { get; set; }

    /// <summary>Capture the mouse on the first click (disable for tests/tools).</summary>
    [Export] public bool CaptureMouseOnClick { get; set; } = true;

    private MechController? _mech;
    private CommandSender? _sender;
    private GameClock? _clock;
    private bool _jumpLatched;
    private bool _quickBoostLatched;
    private bool _cycleLockLatched;
    private bool _fireShoulderLatched;
    private bool _reloadLatched;
    private bool _suppressMouseFire;

    /// <summary>Fallback aim distance when no camera rig supplies an aim point, m.</summary>
    public const float FallbackAimDistance = 300f;

    /// <summary>
    /// World point under the crosshair, set every frame by <see cref="MechCameraRig"/>. When unset,
    /// a point straight along the aim from the mech's head is used.
    /// </summary>
    public Vector3? AimPoint { get; set; }

    public MechAim Aim { get; } = new();

    /// <summary>Commands sent since this node was ready (debug/test stat).</summary>
    public long CommandsSent { get; private set; }

    public override void _Ready()
    {
        _mech = GetNodeOrNull<MechController>(MechPath);
        Bootstrap.Services.TryGet(out _sender);
        if (Bootstrap.Services.TryGet(out _clock))
            _clock.Register(this, TickOrder);
        if (_mech is not null) Aim.Reset(_mech.BodyYaw);
    }

    public override void _ExitTree()
    {
        _clock?.Unregister(this);
        if (Input.MouseMode == Input.MouseModeEnum.Captured) Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (Bootstrap.CommandViewActive) return; // F4.1: Command View owns the mouse and keys
        switch (@event)
        {
            case InputEventMouseMotion motion when Input.MouseMode == Input.MouseModeEnum.Captured:
                Look(-motion.Relative.X * MouseSensitivity, -motion.Relative.Y * MouseSensitivity * (InvertY ? -1f : 1f));
                break;
            case InputEventMouseButton { Pressed: true } when CaptureMouseOnClick && Input.MouseMode != Input.MouseModeEnum.Captured:
                Input.MouseMode = Input.MouseModeEnum.Captured;
                // Action state already saw this click; don't let the capture click fire a weapon.
                _suppressMouseFire = true;
                GetViewport().SetInputAsHandled();
                break;
            case InputEventKey { Pressed: true, Keycode: Key.Escape } when Input.MouseMode == Input.MouseModeEnum.Captured:
                Input.MouseMode = Input.MouseModeEnum.Visible;
                GetViewport().SetInputAsHandled();
                break;
        }
        if (@event.IsActionPressed("jump")) _jumpLatched = true;
        if (@event.IsActionPressed("quick_boost")) _quickBoostLatched = true;
        if (@event.IsActionPressed("lock_cycle")) _cycleLockLatched = true;
        if (@event.IsActionPressed("fire_shoulder")) _fireShoulderLatched = true;
        if (@event.IsActionPressed("reload")) _reloadLatched = true;
    }

    public override void _Process(double delta)
    {
        if (_suppressMouseFire && !Input.IsMouseButtonPressed(MouseButton.Left) && !Input.IsMouseButtonPressed(MouseButton.Right))
            _suppressMouseFire = false;

        var stick = Bootstrap.CommandViewActive ? Vector2.Zero : Input.GetVector("look_left", "look_right", "look_up", "look_down");
        if (stick != Vector2.Zero)
        {
            // Squared response curve: fine aim near the centre, full speed at the edge.
            float scale = stick.Length() * StickLookSpeed * (float)delta;
            var dir = stick.Normalized() * scale;
            Look(-dir.X, -dir.Y * (InvertY ? -1f : 1f));
        }
        else if (_mech is not null)
        {
            Aim.Constrain(_mech.BodyYaw, _mech.Stats);
        }
    }

    private void Look(float deltaYaw, float deltaPitch)
    {
        if (_mech is null) return;
        Aim.ApplyLook(deltaYaw, deltaPitch, _mech.BodyYaw, _mech.Stats);
    }

    /// <summary>Builds the command for this tick from current device state and clears latched presses.</summary>
    public PlayerInputCommand SampleCommand(long tick)
    {
        if (Bootstrap.CommandViewActive)
        {
            // F4.1: the pilot is in Command View; until Hold mode (F4.2) the mech stands still and holds fire.
            _jumpLatched = _quickBoostLatched = _cycleLockLatched = _fireShoulderLatched = _reloadLatched = false;
            return new PlayerInputCommand
            {
                ClientTick = (uint)tick, AimYaw = Aim.Yaw, AimPitch = Aim.Pitch, AimPoint = AimPoint ?? FallbackAimPoint(),
            };
        }
        var move = Input.GetVector("move_left", "move_right", "move_forward", "move_back");
        bool fireRight = Input.IsActionPressed("fire_right") && !(_suppressMouseFire && Input.IsMouseButtonPressed(MouseButton.Right));
        bool fireLeft = Input.IsActionPressed("fire_left") && !(_suppressMouseFire && Input.IsMouseButtonPressed(MouseButton.Left));
        if (Bootstrap.BuildModeActive)
        {
            // Build mode (F3.3) owns LMB/RMB and R: no firing, no reload, no shoulder salvo.
            fireRight = fireLeft = false;
            _fireShoulderLatched = false;
            _reloadLatched = false;
        }
        var cmd = new PlayerInputCommand
        {
            ClientTick = (uint)tick,
            MoveX = move.X,
            MoveForward = -move.Y,
            AimYaw = Aim.Yaw,
            AimPitch = Aim.Pitch,
            // Presses are latched from input events (which arrive before any _Process), so a press is
            // sent exactly once even when several sim ticks run in one frame.
            Buttons = (_jumpLatched ? MechButtons.Jump : MechButtons.None)
                | (_quickBoostLatched ? MechButtons.QuickBoost : MechButtons.None)
                | (Input.IsActionPressed("boost") ? MechButtons.Boost : MechButtons.None)
                | (fireRight ? MechButtons.FireRight : MechButtons.None)
                | (fireLeft ? MechButtons.FireLeft : MechButtons.None)
                | (_cycleLockLatched ? MechButtons.CycleLock : MechButtons.None)
                | (_fireShoulderLatched ? MechButtons.FireShoulder : MechButtons.None)
                | (_reloadLatched ? MechButtons.Reload : MechButtons.None),
            AimPoint = AimPoint ?? FallbackAimPoint(),
        };
        _jumpLatched = false;
        _quickBoostLatched = false;
        _cycleLockLatched = false;
        _fireShoulderLatched = false;
        _reloadLatched = false;
        return cmd;
    }

    private Vector3 FallbackAimPoint()
    {
        var head = _mech is not null ? _mech.GlobalPosition + Vector3.Up * 3.5f : Vector3.Zero;
        var forward = Basis.FromEuler(new Vector3(Aim.Pitch, Aim.Yaw, 0f)) * Vector3.Forward;
        return head + forward * FallbackAimDistance;
    }

    public void SimTick(long tick, float dt)
    {
        if (_sender is null || _mech is null) return;
        _sender.Send(SampleCommand(tick));
        CommandsSent++;
    }
}
