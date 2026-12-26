namespace Bulwark.Mech;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Data;
using Bulwark.Net;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Targets;
using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Host-side mech body (F1.1). Receives validated intent from <see cref="Commands.MechCommands"/>,
/// steps the pure <see cref="MechMotor"/> each physics frame and moves with Jolt via MoveAndSlide.
/// Never reads input devices: the local pilot's input arrives as commands like everyone else's.
/// <para>Its stats come from its parts (F1.4): the exported part IDs are assembled through the
/// <see cref="DefCatalog"/>. A loadout that can't launch (unknown part, overweight, bad slot) leaves
/// the mech inert and unregistered, so the host rejects its pilot's commands.</para>
/// </summary>
public partial class MechController : CharacterBody3D, IMechInputSink, IWeaponHost, Bulwark.Sim.Corpses.IBodyPusher, Bulwark.Sim.Combat.IAggroTarget,
    IDownable, Commands.IDebugRepairable, Commands.IHoldable
{
    public const uint LayerTerrain = 1u << 0;
    public const uint LayerStaticWorld = 1u << 1;
    public const uint LayerMechs = 1u << 2;

    /// <summary>Right-arm muzzle relative to the mech origin, facing −Z (left arm is mirrored in X).</summary>
    public static readonly Vector3 RightArmMuzzleOffset = new(1.3f, 2.6f, -0.8f);

    /// <summary>Shoulder launcher relative to the mech origin, facing −Z.</summary>
    public static readonly Vector3 ShoulderMuzzleOffset = new(0.9f, 3.4f, 0.3f);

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
    private MechFcs? _fcs;
    private TargetRegistry? _targets;
    private SimWorld? _world;
    private bool _cycleLockRequested;
    private bool _fireShoulderRequested;
    private bool _reloadRequested;
    private readonly DebugStat?[] _ammoStats = new DebugStat?[3];
    private readonly string[] _weaponNames = { "", "", "" };
    private bool _hasLeadPoint;
    private Vector3 _leadPoint;

    /// <summary>Current armour points (GDD §3.2). Starts at the body's AP; damage arrives in F2.</summary>
    public float CurrentAP { get; private set; }
    private DebugStat? _primaryStat;
    private DebugStat? _locksStat;
    private DebugStat? _inBoxStat;

    /// <summary>Fire control (lock box, soft-lock, multi-lock); null until the loadout is assembled.</summary>
    public MechFcs? Fcs => _fcs;

    public Vector3 WorldPosition => GlobalPosition;

    /// <summary>Shots fired by this mech's weapons since launch.</summary>
    public long ShotsFired => _weapons?.ShotsFired ?? 0;

    public MechLoadout Loadout => new(LegsId, BodyId, NullIfEmpty(RightArmId), NullIfEmpty(LeftArmId), NullIfEmpty(ShoulderId));

    /// <summary>Current energy pool (host state; read-only for HUD/overlay).</summary>
    public MechEnergy Energy => _energy;

    /// <summary>Hold-boost was active during the last physics step.</summary>
    public bool IsBoosting => _state.Boosting;

    /// <summary>The jump jets fired during the last physics step.</summary>
    public bool IsJetting => _state.Jetting;

    public float BodyYaw => _state.BodyYaw;

    public Vector3 MotorVelocity => _state.Velocity;

    // IBodyPusher (F2.5): mechs shove corpses aside without being slowed.
    private Bulwark.Sim.Corpses.CorpseSim? _corpses;

    public Vector3 PusherPosition => GlobalPosition;

    public Vector3 PusherVelocity => Velocity;

    public float PusherRadius => 1.6f;

    public float PusherHeight => 4f;

    // IAggroTarget (F2.6): enemies aggro on, surround and bite the mech.
    private Bulwark.Sim.Combat.AggroTargets? _aggro;
    private Bulwark.Sim.Swarm.EnemySim? _enemies;
    private Bulwark.Core.EventBus? _events;
    private readonly int[] _crowdSlots = new int[64];
    private readonly CrowdContact[] _crowd = new CrowdContact[64];
    private float _dashTime;

    /// <summary>How long after a quick-boost the mech counts as dashing (ploughs through crowds), s.</summary>
    public const float DashCrowdSeconds = 0.35f;

    public int TargetId => PeerId;

    public Bulwark.Sim.Combat.TargetKind Kind => Bulwark.Sim.Combat.TargetKind.Player;

    public Vector3 FeetPosition => GlobalPosition;

    public float BodyRadius => PusherRadius;

    public float BodyHeight => PusherHeight;

    Vector3 Bulwark.Sim.Combat.IAggroTarget.Velocity => Velocity;

    /// <summary>Downed mechs drop out: enemies ignore them and hits no longer land (F2.9).</summary>
    public bool IsAlive => Launched && IsInsideTree() && !IsDowned;

    public float KineticArmour => Assembly?.Body.KineticArmour ?? 0f;

    public float EnergyArmour => Assembly?.Body.EnergyArmour ?? 0f;

    public Bulwark.Sim.Combat.CombatantKind CombatKind => Bulwark.Sim.Combat.CombatantKind.Player;

    /// <summary>Enemies the crowd query found touching the mech last physics step (debug/tests).</summary>
    public int CrowdContactCount { get; private set; }

    /// <summary>True if the swarm blocked the last move (tests/HUD).</summary>
    public bool CrowdBlocked { get; private set; }

    /// <summary>
    /// Host damage entry point. <paramref name="fromDir"/> is the direction the hit pushes (attacker → mech).
    /// Impulse-only hits (0 damage, e.g. NPC → player) still count toward knockdown (GDD §3.6).
    /// </summary>
    public void ApplyDamage(in Bulwark.Sim.Combat.DamageResult result, Vector3 hitPoint, Vector3 fromDir, int attackerId)
    {
        if (IsDowned || !Launched) return;
        float impulse = result.Impulse * _impulseScale;
        if (result.Damage > 0f)
        {
            CurrentAP = MathF.Max(0f, CurrentAP - result.Damage);
            _events?.Publish(new Bulwark.Sim.Combat.MechDamaged(PeerId, result.Damage, hitPoint, fromDir, CurrentAP));
            if (CurrentAP <= 0f)
            {
                GoDowned(fromDir, impulse);
                return;
            }
        }
        if (impulse > 0f && Launched && IsInsideTree() && MechKnockdown.AddImpulse(ref _kd, impulse, fromDir, Stability, KnockdownRules))
            BeginTumble();
    }

    // ---- Knockdown (F2.8) ----

    private MechKnockdown _kd;
    private float _impulseScale = Bulwark.Sim.Combat.CombatRules.Default.MechImpulseScale;
    private RigidBody3D? _tumble;
    private float _restTimer;
    private Transform3D _getUpFrom = Transform3D.Identity;
    private Bulwark.Sim.Flow.FlowFieldService? _flow;

    /// <summary>Centre of the tumble body above the feet, m (matches the capsule's centre).</summary>
    public const float TumbleCentreHeight = 2f;

    /// <summary>Tumble body counts as settled below these speeds for this long.</summary>
    public const float RestLinearSpeed = 0.5f, RestAngularSpeed = 0.6f, RestHoldSeconds = 0.3f;

    public float Stability => Assembly?.Legs.Stability ?? 100f;

    public KnockdownRules KnockdownRules =>
        Assembly is { } a && a.Rules.Knockdown.Window > 0f ? a.Rules.Knockdown : KnockdownRules.Default;

    /// <summary>Knockdown state (host; read-only for tests/HUD).</summary>
    public MechKnockdown Knockdown => _kd;

    /// <summary>The Jolt body driving the mech while it tumbles, else null.</summary>
    public RigidBody3D? TumbleBody => _tumble;

    private Node3D? Visual => GetNodeOrNull<Node3D>("Visual");

    private CollisionShape3D? BodyShape => GetNodeOrNull<CollisionShape3D>("Shape");

    // ---- Hold mode (F4.2, GDD §5.2) ----

    /// <summary>True while the pilot is in Command View: the mech stands still and auto-defends.</summary>
    public bool HoldMode { get; private set; }

    /// <summary>Net id of the enemy Hold mode is engaging (0 = none).</summary>
    public int HoldTargetNetId { get; private set; }

    public const float HoldRetargetInterval = 0.25f;

    private float _holdRetarget;
    private readonly int[] _holdScratch = new int[512];
    private Func<Vector3, Vector3, bool>? _holdClear;

    public void SetHoldMode(bool on)
    {
        if (HoldMode == on) return;
        HoldMode = on;
        HoldTargetNetId = 0;
        _holdRetarget = 0f;
        // Stand still, hold fire until a target is chosen (and, on exit, until the pilot's next command).
        _intent = new MechIntent { AimYaw = _intent.AimYaw, AimPitch = _intent.AimPitch, AimPoint = _intent.AimPoint };
        _jumpRequested = _quickBoostRequested = _fireShoulderRequested = _reloadRequested = _cycleLockRequested = false;
    }

    /// <summary>Picks / keeps a target and writes the intent: aim at its lead point, fire arms when lined up.</summary>
    private void StepHold(float dt)
    {
        var enemies = _enemies;
        var intent = new MechIntent { AimYaw = _intent.AimYaw, AimPitch = _intent.AimPitch, AimPoint = _intent.AimPoint };
        if (enemies is null || Assembly is null || !_kd.CanAct) { _intent = intent; return; }
        var basis = Basis.FromEuler(new Vector3(0f, _state.BodyYaw, 0f));
        var head = GlobalPosition + basis * Assembly.Body.HeadCameraOffset;
        float range = Assembly.Body.LockRange;
        _holdClear ??= HoldLineClear;

        int slot = HoldTargetNetId != 0 ? enemies.SlotOf((ushort)HoldTargetNetId) : -1;
        if (slot >= 0 && enemies.Position[slot].DistanceTo(head) > range) slot = -1;
        _holdRetarget -= dt;
        if (_holdRetarget <= 0f || slot < 0)
        {
            _holdRetarget = HoldRetargetInterval;
            slot = HoldTargeting.Pick(enemies, head, range, TargetId, _holdClear, _holdScratch);
            HoldTargetNetId = slot >= 0 ? enemies.NetId[slot] : 0;
        }
        if (slot < 0) { _intent = intent; return; }

        var primary = _weapons?.Weapon(WeaponSlot.RightArm) ?? _weapons?.Weapon(WeaponSlot.LeftArm);
        float speed = primary?.ProjectileSpeed ?? 300f;
        var lead = Ballistics.InterceptPoint(head, enemies.Position[slot], enemies.Velocity[slot], speed);
        var d = lead - head;
        intent.AimYaw = MathF.Atan2(-d.X, -d.Z);
        intent.AimPitch = Math.Clamp(MathF.Atan2(d.Y, MathF.Sqrt(d.X * d.X + d.Z * d.Z)), -Stats.PitchLimit, Stats.PitchLimit);
        intent.AimPoint = lead;
        // Arms fire once the body has turned within the aim-lead limit of the target.
        bool lined = MathF.Abs(MechMotor.AngleDelta(_state.BodyYaw, intent.AimYaw)) <= Stats.MaxAimLead;
        float frac = _energy.Fraction(EnergyStats);
        intent.FireRight = lined && _weapons?.Weapon(WeaponSlot.RightArm) is { } r && (!r.IsEnergyWeapon || HoldTargeting.CanFireEnergy(frac));
        intent.FireLeft = lined && _weapons?.Weapon(WeaponSlot.LeftArm) is { } l && (!l.IsEnergyWeapon || HoldTargeting.CanFireEnergy(frac));
        _intent = intent;
    }

    /// <summary>Line of sight for Hold targeting: terrain, static props (incl. the FOB) and barricade cells.</summary>
    private bool HoldLineClear(Vector3 from, Vector3 to)
    {
        if (_world?.HeightField is { } hf && hf.IntersectSegment(from, to, out float _)) return false;
        if (_world?.Statics is { } statics && statics.Raycast(from, to, out _, out _)) return false;
        if (_world?.Flow is { } flow)
        {
            var g = flow.Grid;
            float len = new Vector2(to.X - from.X, to.Z - from.Z).Length();
            int steps = Math.Max(1, (int)(len / g.CellSize));
            for (int i = 1; i < steps; i++)
            {
                var p = from.Lerp(to, (float)i / steps);
                if (p.X < g.OriginX || p.Z < g.OriginZ || p.X >= g.MaxX || p.Z >= g.MaxZ) continue;
                if (flow.Kind[g.IndexOf(p.X, p.Z)] == Bulwark.Sim.Flow.CellKind.Blocker) return false;
            }
        }
        return true;
    }

    // ---- Downed (F2.9, GDD §3.7) ----

    /// <summary>At 0 AP: can't act, collapses and stays down until revived (F6.7) or debug-repaired.</summary>
    public bool IsDowned { get; private set; }

    private float _downedRestTime;
    private StandardMaterial3D? _downedOverlay;

    /// <summary>Collapse launch as a fraction of the knockdown launch when the killing hit was light.</summary>
    public const float CollapseLaunchFraction = 0.2f;

    private void GoDowned(Vector3 fromDir, float impulse)
    {
        IsDowned = true;
        _downedRestTime = 0f;
        _fcs?.ClearLocks();
        if (_tumble is null)
        {
            // Slump where it stands; a heavy killing hit flings it like a knockdown.
            var flat = new Vector3(fromDir.X, 0f, fromDir.Z);
            _kd = new MechKnockdown
            {
                Phase = KnockdownPhase.Tumbling,
                HitDir = flat.LengthSquared() > 1e-8f ? flat.Normalized() : GlobalBasis * Vector3.Back,
            };
            float overload = Stability > 0f ? impulse / Stability : 0f;
            BeginTumble(Math.Clamp(overload, CollapseLaunchFraction, 2f));
        }
        else
        {
            _kd.Phase = KnockdownPhase.Tumbling;
            _kd.PhaseTime = 0f;
        }
        SetDownedLook(true);
        _events?.Publish(new Bulwark.Sim.Combat.PlayerDowned(PeerId, GlobalPosition));
    }

    /// <summary>Downed: the tumble body keeps driving the mech until it settles, then is frozen. Nothing else runs.</summary>
    private void StepDowned(float dt)
    {
        _jumpRequested = false;
        _quickBoostRequested = false;
        if (_tumble is null) return;
        FollowTumbleBody();
        bool still = _tumble.LinearVelocity.Length() < RestLinearSpeed && _tumble.AngularVelocity.Length() < RestAngularSpeed;
        _downedRestTime = still ? _downedRestTime + dt : 0f;
        if (_downedRestTime >= 1f && !_tumble.Freeze) _tumble.Freeze = true; // a wreck at rest costs no physics
    }

    private void FollowTumbleBody()
    {
        var t = _tumble!.GlobalTransform;
        var centre = t * new Vector3(0f, TumbleCentreHeight, 0f);
        GlobalPosition = centre - new Vector3(0f, TumbleCentreHeight, 0f);
        Rotation = new Vector3(0f, _state.BodyYaw, 0f);
        if (Visual is { } v) v.Transform = GlobalTransform.AffineInverse() * t;
        Velocity = _tumble.Freeze ? Vector3.Zero : _tumble.LinearVelocity;
    }

    /// <summary>Back in action at full AP (debug now; revive in F6.7 restores a fraction). Stands up via the get-up blend.</summary>
    private void Revive(float apFraction)
    {
        CurrentAP = (Assembly?.Body.AP ?? 0f) * apFraction;
        if (!IsDowned) return;
        IsDowned = false;
        SetDownedLook(false);
        if (_tumble is not null)
        {
            _tumble.Freeze = false;
            _kd.Phase = KnockdownPhase.Resting;
            _kd.PhaseTime = KnockdownRules.RestSeconds; // next step starts the get-up
        }
        _events?.Publish(new Bulwark.Sim.Combat.PlayerRevived(PeerId, GlobalPosition));
    }

    public void DebugDown()
    {
        if (IsDowned || !Launched) return;
        var r = new Bulwark.Sim.Combat.DamageResult(CurrentAP + 1f, 0f);
        ApplyDamage(r, GlobalPosition + Vector3.Up * 2f, GlobalBasis * Vector3.Back, PeerId);
    }

    public void DebugRepair() => Revive(1f);

    /// <summary>Dark overlay and visor off while Downed (presentation on the mech's own visual).</summary>
    private void SetDownedLook(bool downed)
    {
        if (GetNodeOrNull<Node3D>("Visual/Head/Visor") is { } visor) visor.Visible = !downed;
        _downedOverlay ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.02f, 0.02f, 0.02f, 0.6f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        if (Visual is { } v)
            foreach (var child in v.GetChildren())
                if (child is MeshInstance3D mesh) mesh.MaterialOverlay = downed ? _downedOverlay : null;
    }

    private void BeginTumble(float overload = -1f)
    {
        var rules = KnockdownRules;
        var dir = _kd.HitDir.LengthSquared() > 1e-8f ? _kd.HitDir.Normalized() : GlobalBasis * Vector3.Back;
        var body = new RigidBody3D
        {
            Name = "TumbleBody",
            TopLevel = true,
            Mass = MathF.Max(500f, Assembly?.TotalWeight ?? 5000f),
            CollisionLayer = LayerMechs,
            CollisionMask = LayerTerrain | LayerStaticWorld,
            ContinuousCd = true,
            CanSleep = false,
            LinearDamp = 0.3f,
            AngularDamp = 1.0f,
            CenterOfMassMode = RigidBody3D.CenterOfMassModeEnum.Custom,
            CenterOfMass = new Vector3(0f, TumbleCentreHeight, 0f),
            PhysicsMaterialOverride = new PhysicsMaterial { Friction = 0.9f, Bounce = 0.05f },
        };
        body.AddChild(new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = new Vector3(1.8f, 3.8f, 1.4f) },
            Position = new Vector3(0f, TumbleCentreHeight, 0f),
        });
        AddChild(body);
        body.GlobalTransform = GlobalTransform;
        float strength = overload >= 0f ? overload : Math.Clamp(_kd.Overload, 1f, 2f);
        float up = Math.Clamp(strength, 0f, 1f);
        body.LinearVelocity = new Vector3(Velocity.X, 0f, Velocity.Z) * 0.5f + dir * (rules.LaunchSpeed * strength) + Vector3.Up * (rules.LaunchUpSpeed * up);
        body.AngularVelocity = Vector3.Up.Cross(dir).Normalized() * (rules.Spin * MathF.Max(up, 0.6f));
        _tumble = body;
        _restTimer = 0f;
        _state.Velocity = Vector3.Zero;
        _state.Boosting = false;
        _state.Jetting = false;
        Velocity = Vector3.Zero;
        BodyShape?.SetDeferred(CollisionShape3D.PropertyName.Disabled, true);
        _events?.Publish(new Bulwark.Sim.Combat.MechKnockedDown(PeerId, dir, GlobalPosition));
    }

    /// <summary>While down: no motor, no crowd push, no fire. The tumble body drives the mech node and its visual.</summary>
    private void StepKnockedDown(float dt)
    {
        var rules = KnockdownRules;
        _energy.Update(dt, EnergyStats);
        bool resting = false;
        if (_tumble is not null)
        {
            FollowTumbleBody();
            bool still = _tumble.LinearVelocity.Length() < RestLinearSpeed && _tumble.AngularVelocity.Length() < RestAngularSpeed;
            _restTimer = still ? _restTimer + dt : 0f;
            resting = _restTimer >= RestHoldSeconds;
        }

        bool getUpPressed = _jumpRequested || _quickBoostRequested || _intent.Boost;
        _jumpRequested = false;
        _quickBoostRequested = false;
        if (getUpPressed) MechKnockdown.TryEarlyGetUp(ref _kd, ref _energy, EnergyStats, rules);

        var before = _kd.Phase;
        MechKnockdown.Step(ref _kd, dt, resting, Stability, rules);
        if (_kd.Phase == KnockdownPhase.GettingUp && _tumble is not null) EndTumble();

        if (_kd.Phase == KnockdownPhase.GettingUp)
        {
            float f = Math.Clamp(_kd.PhaseTime / rules.GetUpSeconds, 0f, 1f);
            f = f * f * (3f - 2f * f);
            if (Visual is { } v) v.Transform = _getUpFrom.InterpolateWith(Transform3D.Identity, f);
            Velocity = new Vector3(0f, MathF.Min(Velocity.Y, 0f) - Stats.Gravity * dt, 0f);
            MoveAndSlide();
        }
        else if (_kd.Phase == KnockdownPhase.Standing && before != KnockdownPhase.Standing)
        {
            if (Visual is { } v) v.Transform = Transform3D.Identity;
            Velocity = Vector3.Zero;
            _state.Velocity = Vector3.Zero;
            _events?.Publish(new Bulwark.Sim.Combat.MechGotUp(PeerId, GlobalPosition));
        }
    }

    /// <summary>Hands control back from the Jolt body: stand the CharacterBody where the body lies, outside props.</summary>
    private void EndTumble()
    {
        var body = _tumble!;
        var t = body.GlobalTransform;
        var centre = t * new Vector3(0f, TumbleCentreHeight, 0f);
        var pos = new Vector3(centre.X, centre.Y - TumbleCentreHeight, centre.Z);
        var flow = _flow?.Current;
        if (flow is not null && flow.IsSolidAt(pos.X, pos.Z) && flow.TryNearestFree(pos.X, pos.Z, 8, out float fx, out float fz))
        {
            pos.X = fx;
            pos.Z = fz;
        }
        if (_world?.HeightField is { } hf) pos.Y = MathF.Max(pos.Y, hf.Sample(pos.X, pos.Z));
        // Face where the body's front ended up (flattened), so the get-up doesn't spin.
        var fwd = t.Basis * Vector3.Forward;
        if (new Vector2(fwd.X, fwd.Z).LengthSquared() > 0.04f)
        {
            _state.BodyYaw = MechMotor.WrapAngle(MathF.Atan2(-fwd.X, -fwd.Z));
        }
        GlobalPosition = pos;
        Rotation = new Vector3(0f, _state.BodyYaw, 0f);
        _getUpFrom = GlobalTransform.AffineInverse() * t;
        RemoveChild(body);
        body.QueueFree();
        _tumble = null;
        Velocity = Vector3.Zero;
        BodyShape?.SetDeferred(CollisionShape3D.PropertyName.Disabled, false);
        ResetPhysicsInterpolation();
    }

    /// <summary>Ends any knockdown at once (teleports, tests).</summary>
    private void ClearKnockdown()
    {
        if (_tumble is not null)
        {
            RemoveChild(_tumble);
            _tumble.QueueFree();
            _tumble = null;
            BodyShape?.SetDeferred(CollisionShape3D.PropertyName.Disabled, false);
        }
        _kd = default;
        if (IsDowned)
        {
            IsDowned = false;
            SetDownedLook(false);
        }
        if (Visual is { } v) v.Transform = Transform3D.Identity;
    }

    /// <summary>Body yaw change during the last physics step, rad (debug/test stat).</summary>
    public float LastYawStep { get; private set; }

    /// <summary>The marker the first-person camera sits on (GDD §4).</summary>
    public Node3D? HeadCamera => GetNodeOrNull<Node3D>("HeadCamera");

    public override void _Ready()
    {
        if (Bootstrap.Services.TryGet<DefCatalog>(out var catalog))
        {
            ApplyLoadout(catalog);
            _impulseScale = catalog.CombatRules.MechImpulseScale;
        }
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
        if (Bootstrap.Services.TryGet(out _corpses))
            _corpses.Pushers.Add(this);
        if (Bootstrap.Services.TryGet(out _aggro))
            _aggro.Add(this);
        Bootstrap.Services.TryGet(out _enemies);
        Bootstrap.Services.TryGet(out _events);
        Bootstrap.Services.TryGet(out _targets);
        Bootstrap.Services.TryGet(out _world);
        Bootstrap.Services.TryGet(out _flow);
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
            _primaryStat = stats.GetOrAdd(category, "lock primary");
            _locksStat = stats.GetOrAdd(category, "missile locks");
            _inBoxStat = stats.GetOrAdd(category, "in lock box");
            _ammoStats[0] = stats.GetOrAdd(category, "ammo R (-1 reload)");
            _ammoStats[1] = stats.GetOrAdd(category, "ammo L (-1 reload)");
            _ammoStats[2] = stats.GetOrAdd(category, "ammo S (-1 reload)");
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
        _corpses?.Pushers.Remove(this);
        _aggro?.Remove(this);
        if (Bootstrap.Services.TryGet<DebugStats>(out var stats))
            stats.RemoveCategory($"Mech p{PeerId}");
    }

    public void SetIntent(in MechIntent intent)
    {
        if (HoldMode) return; // F4.2: the host drives aim and fire while the pilot is in Command View
        _intent = intent;
        _jumpRequested |= intent.Jump;
        _quickBoostRequested |= intent.QuickBoost;
        _cycleLockRequested |= intent.CycleLock;
        _fireShoulderRequested |= intent.FireShoulder;
        _reloadRequested |= intent.Reload;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        if (IsDowned)
        {
            StepDowned(dt);
            return;
        }
        if (_kd.IsDown)
        {
            StepKnockedDown(dt);
            return;
        }
        if (_kd.ImmunityLeft > 0f || _kd.Gauge > 0f) MechKnockdown.Step(ref _kd, dt, false, Stability, KnockdownRules);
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
        ResolveCrowd(dt);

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

    /// <summary>
    /// Swarm vs mech (F2.6): enemies touching the mech either get shoved out of its way or, if the crowd ahead is
    /// too dense for the current push strength (walk / hold-boost / dash), block the move. Enemies never overlap.
    /// </summary>
    private void ResolveCrowd(float dt)
    {
        CrowdContactCount = 0;
        CrowdBlocked = false;
        if (_dashTime > 0f) _dashTime -= dt;
        if (_state.QuickBoosted) _dashTime = DashCrowdSeconds;
        var enemies = _enemies;
        if (enemies is null || enemies.Count == 0) return;
        var feet = GlobalPosition;
        int n = enemies.CrowdContacts(feet, PusherRadius, PusherHeight, 0.15f, _crowdSlots);
        CrowdContactCount = n;
        if (n == 0) return;
        for (int i = 0; i < n; i++)
        {
            int s = _crowdSlots[i];
            _crowd[i] = new CrowdContact { Position = enemies.Position[s], Radius = enemies.Types[enemies.TypeId[s]].Radius, Height = enemies.Types[enemies.TypeId[s]].Height };
        }
        var vel = _state.Velocity;
        bool shove = CrowdBlocking.Resolve(feet, PusherRadius, ref vel, _state.Boosting, _dashTime > 0f, _crowd.AsSpan(0, n), out _);
        CrowdBlocked = !shove && new Vector2(vel.X - _state.Velocity.X, vel.Z - _state.Velocity.Z).LengthSquared() > 1e-4f;
        _state.Velocity = vel;
        var moveFor = shove ? vel : Vector3.Zero;
        for (int i = 0; i < n; i++)
        {
            var delta = CrowdBlocking.PushOut(feet, PusherRadius, _crowd[i], moveFor, dt);
            if (delta != Vector3.Zero) enemies.Shove(_crowdSlots[i], delta);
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
        _weapons = new MechWeapons(Assembly.RightArm, Assembly.LeftArm, Assembly.Shoulder, seed: (uint)(PeerId * 2654435761u + 1u));
        _fcs = new MechFcs(Assembly.Body.LockBoxSize, Assembly.Body.LockRange, Assembly.Body.MaxLocks, Assembly.Shoulder);
        if (HeadCamera is { } head) head.Position = Assembly.Body.HeadCameraOffset;
        CurrentAP = Assembly.Body.AP;
        var ids = new[] { Loadout.RightArmId, Loadout.LeftArmId, Loadout.ShoulderId };
        for (int i = 0; i < 3; i++)
            _weaponNames[i] = ids[i] is { } id && catalog.TryGet<WeaponDef>(id, out var def) ? def.DisplayName : "";
    }

    /// <summary>Host weapons step (MechWeaponsSystem, tick order +50).</summary>
    public void StepWeapons(float dt, ProjectilePool pool)
    {
        if (_weapons is null || !Launched) return;
        if (HoldMode && !IsDowned) StepHold(dt);
        if (IsDowned)
        {
            _hasLeadPoint = false;
            _fireShoulderRequested = false;
            _reloadRequested = false;
            _cycleLockRequested = false;
            return;
        }
        var basis = Basis.FromEuler(new Vector3(0f, _state.BodyYaw, 0f));

        // FCS first, so this tick's shots use this tick's lock.
        bool hasLock = false;
        LockCandidate lockTarget = default;
        if (_fcs is not null && _targets is not null)
        {
            var fcsInput = new FcsInput
            {
                Head = GlobalPosition + basis * (Assembly?.Body.HeadCameraOffset ?? new Vector3(0f, 3.6f, 0f)),
                AimYaw = _intent.AimYaw,
                AimPitch = _intent.AimPitch,
                CycleLock = _cycleLockRequested,
            };
            _cycleLockRequested = false;
            _fcs.Step(fcsInput, _targets, _world, dt);
            hasLock = _fcs.TryGetPrimary(_targets, out lockTarget);
            if (_primaryStat is not null)
            {
                _primaryStat.Value = _fcs.PrimaryId;
                _locksStat!.Value = _fcs.TotalLocks;
                _inBoxStat!.Value = _fcs.CandidateCount;
            }
        }

        var right = RightArmMuzzleOffset;
        var left = new Vector3(-right.X, right.Y, right.Z);
        var input = new WeaponFireInput
        {
            FireRight = _intent.FireRight && _kd.CanAct,
            FireLeft = _intent.FireLeft && _kd.CanAct,
            AimPoint = _intent.AimPoint,
            AimForward = Basis.FromEuler(new Vector3(_intent.AimPitch, _intent.AimYaw, 0f)) * Vector3.Forward,
            RightMuzzle = GlobalPosition + basis * right,
            LeftMuzzle = GlobalPosition + basis * left,
            ShoulderMuzzle = GlobalPosition + basis * ShoulderMuzzleOffset,
            FireShoulder = _fireShoulderRequested && _kd.CanAct,
            Reload = _reloadRequested,
            HasLockTarget = hasLock,
            LockTargetPosition = lockTarget.Position,
            LockTargetVelocity = lockTarget.Velocity,
        };
        _fireShoulderRequested = false;
        _reloadRequested = false;

        // Lead point the HUD shows: where the primary arm weapon's rounds meet the soft-locked target.
        var leadWeapon = _weapons.Weapon(WeaponSlot.RightArm) ?? _weapons.Weapon(WeaponSlot.LeftArm);
        _hasLeadPoint = hasLock && leadWeapon is not null;
        if (_hasLeadPoint)
        {
            var muzzle = _weapons.Weapon(WeaponSlot.RightArm) is not null ? input.RightMuzzle : input.LeftMuzzle;
            _leadPoint = Ballistics.InterceptPoint(muzzle, lockTarget.Position, lockTarget.Velocity, leadWeapon!.Value.ProjectileSpeed);
        }
        _weapons.Step(input, dt, pool, PeerId, ref _energy, EnergyStats, _fcs);
        for (int i = 0; i < 3; i++)
            if (_ammoStats[i] is { } stat) stat.Value = IsReloading(i) ? -1 : GetAmmo(i);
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

    // Mech state for the GDScript HUD (F1.8).

    public float GetAP() => CurrentAP;

    public float GetMaxAP() => Assembly?.Body.AP ?? 0f;

    /// <summary>Horizontal speed, m/s.</summary>
    public float GetSpeed() => new Vector2(Velocity.X, Velocity.Z).Length();

    /// <summary>Quick-boost readiness: 0 = just used … 1 = ready.</summary>
    public float GetQuickBoostReady() =>
        Stats.QuickBoostCooldown > 0f ? 1f - Mathf.Clamp(_state.QuickBoostCooldownLeft / Stats.QuickBoostCooldown, 0f, 1f) : 1f;

    public bool IsLaunched() => Launched;

    // Knockdown state for the GDScript HUD (F2.8).

    /// <summary>Knockdown gauge, 0..1 of Stability.</summary>
    public float GetStabilityFraction() => _kd.Fraction(Stability);

    /// <summary>Smallest hit that counts, as a fraction of Stability.</summary>
    public float GetMinHitFraction() => KnockdownRules.MinHitFraction;

    public bool IsKnockedDown() => _kd.IsDown;

    /// <summary>Seconds of knockdown immunity left.</summary>
    public float GetKnockdownImmunity() => _kd.ImmunityLeft;

    public bool CanGetUpEarly() => _kd.CanGetUpEarly(KnockdownRules) && !IsDowned;

    /// <summary>Downed at 0 AP (F2.9).</summary>
    public bool IsMechDowned() => IsDowned;

    public string GetWeaponName(int slot) => slot is >= 0 and < 3 ? _weaponNames[slot] : "";

    public float GetEnergyPerShot(int slot) => _weapons?.Weapon((WeaponSlot)slot)?.EnergyPerShot ?? 0f;

    public bool HasLeadPoint() => _hasLeadPoint;

    public Vector3 GetLeadPoint() => _leadPoint;

    /// <summary>
    /// The soft-lock primary and every missile-locked target: dictionaries {id, position, locks, primary}.
    /// Allocates; call at UI rate only.
    /// </summary>
    public Godot.Collections.Array GetLockTargets()
    {
        var result = new Godot.Collections.Array();
        if (_fcs is null || _targets is null) return result;
        bool primaryListed = false;
        for (int i = 0; i < _fcs.LockSlotCount; i++)
        {
            int id = _fcs.LockSlotTarget(i);
            if (!_targets.TryGetById(id, out var c)) continue;
            bool primary = id == _fcs.PrimaryId;
            primaryListed |= primary;
            result.Add(new Godot.Collections.Dictionary { ["id"] = id, ["position"] = c.Position, ["locks"] = _fcs.LockSlotLocks(i), ["primary"] = primary });
        }
        if (!primaryListed && _fcs.PrimaryId >= 0 && _targets.TryGetById(_fcs.PrimaryId, out var p))
            result.Add(new Godot.Collections.Dictionary { ["id"] = p.Id, ["position"] = p.Position, ["locks"] = 0, ["primary"] = true });
        return result;
    }

    // FCS state for GDScript HUD (F1.8).

    public int GetPrimaryTargetId() => _fcs?.PrimaryId ?? -1;

    public int GetLockCount() => _fcs?.TotalLocks ?? 0;

    public int GetLocksOn(int targetId) => _fcs?.LocksOn(targetId) ?? 0;

    public int GetMaxLocks() => _fcs?.MaxLocks ?? 0;

    // Weapon state for GDScript HUD (F1.8). Slot 0 = right arm, 1 = left arm, 2 = shoulder.

    public bool HasWeapon(int slot) => _weapons?.Weapon((WeaponSlot)slot) is not null;

    public string GetWeaponId(int slot) => _weapons?.Weapon((WeaponSlot)slot)?.Id ?? "";

    public int GetAmmo(int slot) => _weapons?.Ammo((WeaponSlot)slot) ?? 0;

    public int GetMagazineSize(int slot) => _weapons?.MagazineSize((WeaponSlot)slot) ?? 0;

    public bool IsReloading(int slot) => _weapons?.IsReloading((WeaponSlot)slot) ?? false;

    public float GetReloadProgress(int slot) => _weapons?.ReloadProgress((WeaponSlot)slot) ?? 1f;

    public bool IsEnergyWeapon(int slot) => _weapons?.Weapon((WeaponSlot)slot)?.IsEnergyWeapon ?? false;

    /// <summary>Lock box half-angle, radians (box drawn on screen in F1.8).</summary>
    public float GetLockBoxHalfAngle() => _fcs?.HalfAngle ?? 0f;

    /// <summary>Teleports the mech (spawning, tests). Clears velocity.</summary>
    public void Place(Vector3 position, float yaw)
    {
        ClearKnockdown();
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
