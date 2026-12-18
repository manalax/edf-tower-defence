namespace Bulwark.Core;

using System;
using Bulwark.Data;
using Bulwark.Mech;
using Bulwark.Mech.Commands;
using Bulwark.Net;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Mission;
using Bulwark.Sim.Squads;
using Bulwark.Net.Commands;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Targets;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using Godot;

/// <summary>
/// Autoload (registered as "Bootstrap" in project.godot) and composition root. Creates the core
/// services before any scene loads and drives the fixed-step <see cref="GameClock"/> once per frame.
/// Kept deliberately thin: logic lives in pure C# services so it can be unit-tested.
/// </summary>
public partial class Bootstrap : Node
{
    /// <summary>Frames averaged for the sim-time stats (one second at 60 FPS).</summary>
    private const int SimTimeWindow = 60;

    /// <summary>Global service registry. Valid after the autoload has entered the tree.</summary>
    public static ServiceLocator Services { get; private set; } = new();

    public GameClock Clock { get; private set; } = null!;
    public EventBus Events { get; private set; } = null!;
    public DebugStats Debug { get; private set; } = null!;

    private readonly RollingStat _simMs = new(SimTimeWindow);

    public override void _EnterTree()
    {
        Services = new ServiceLocator();
        Clock = new GameClock();
        Events = new EventBus();
        Debug = new DebugStats();
        Services.Register(Clock);
        Services.Register(Events);
        Services.Register(Debug);
        var catalog = DefCatalog.LoadFromFolders(DefCatalog.DefaultFolders);
        Services.Register(catalog);

        // Single player = host with zero remote clients over a loopback transport (ARCHITECTURE §3).
        // M6 swaps the transport for ENet/Steam; everything else stays the same.
        INetTransport transport = new LoopbackTransport();
        var registry = CommandCatalog.CreateRegistry();
        var dispatcher = new CommandDispatcher(registry, Events);
        Services.Register(transport);
        Services.Register(registry);
        Services.Register(dispatcher);
        Services.Register(new CommandSender(transport, registry));
        Clock.Register(new CommandPump(transport, dispatcher), CommandPump.TickOrder);

        var mechs = new MechRegistry();
        Services.Register(mechs);
        MechCommands.Register(dispatcher, mechs);
        DebugMechCommands.Register(dispatcher, mechs, OS.IsDebugBuild());
        HoldCommands.Register(dispatcher, mechs);

        var world = new SimWorld();
        Services.Register(world);

        var targets = new TargetRegistry();
        var dummies = new DummyTargets();
        targets.Add(dummies);
        Services.Register(targets);
        Services.Register(dummies);
        Clock.Register(dummies, DummyTargets.TickOrder);
        var flow = new FlowFieldService(world);
        Services.Register(flow);
        Clock.Register(flow, FlowFieldService.TickOrder);
        FlowCommands.Register(dispatcher, flow, OS.IsDebugBuild());
        Debug.AddProvider("Flow", "generation", () => flow.Generation);
        Debug.AddProvider("Flow", "solve ms", () => flow.LastSolveMs, "0.0");
        Debug.AddProvider("Flow", "latency ms", () => flow.LastLatencyMs, "0.0");
        Debug.AddProvider("Flow", "reachable cells", () => flow.Current?.ReachableCells ?? 0);
        Debug.AddProvider("Flow", "blockers", () => flow.Cost?.BlockerCount ?? 0);
        var enemyTypes = catalog.BuildEnemyTypeTable();
        var enemies = new EnemySim(enemyTypes, world, Events);
        Services.Register(enemies);
        targets.Add(enemies);
        Clock.Register(enemies, EnemySim.TickOrder);
        if (enemyTypes.TryGetTypeId("enemy.skitter", out byte skitter))
        {
            // Debug kinds: 0 = Skitter (F6), 1 = Spitter (F9, F2.7).
            byte spitter = enemyTypes.TryGetTypeId("enemy.spitter", out byte sp) ? sp : skitter;
            SwarmCommands.Register(dispatcher, enemies, world, OS.IsDebugBuild(), new[] { skitter, spitter });
        }
        Debug.AddProvider("Swarm", "alive", () => enemies.Count);
        Debug.AddProvider("Swarm", "at goal", () => enemies.AtGoalCount);
        Debug.AddProvider("Swarm", "spawned total", () => enemies.TotalSpawned);
        Debug.AddProvider("Swarm", "dropped", () => enemies.Dropped);
        Debug.AddProvider("Swarm", "sim ms", () => enemies.LastTickMs, "0.000");
        Debug.AddProvider("Swarm", "neighbour checks", () => enemies.LastNeighbourChecks);
        Debug.AddProvider("Swarm", "killed total", () => enemies.TotalKilled);

        // Aggro & melee (F2.6): mechs register as aggro targets; enemies bite through DamageResolver.
        var aggro = new AggroTargets();
        Services.Register(aggro);
        Services.Register(new DamageFeed(Events));
        enemies.Targets = aggro;
        enemies.Rules = catalog.CombatRules;
        Debug.AddProvider("Swarm", "engaged", () => enemies.EngagedCount);
        Debug.AddProvider("Swarm", "attacking", () => enemies.AttackingCount);
        Debug.AddProvider("Swarm", "decisions/tick", () => enemies.LastDecisions);
        Debug.AddProvider("Swarm", "bites total", () => enemies.TotalBites);

        // Combat (F2.5): corpses, kill stats, damage targets for player projectiles.
        var corpses = new CorpseSim(enemyTypes, world, Events) { Enemies = enemies };
        enemies.Piles = corpses;
        Services.Register(corpses);
        Clock.Register(corpses, CorpseSim.TickOrder);
        var kills = new KillStats(Events);
        Services.Register(kills);
        Debug.AddProvider("Corpses", "live", () => corpses.Count);
        Debug.AddProvider("Corpses", "gibbed total", () => corpses.TotalGibbed);
        Debug.AddProvider("Corpses", "sim ms", () => corpses.LastTickMs, "0.000");
        Debug.AddProvider("Combat", "kills", () => kills.Total);
        Debug.AddProvider("Combat", "hits", () => kills.Hits);
        Debug.AddProvider("Swarm", "deep overlap %", () => enemies.OverlapFraction() * 100f, "0.0");

        var playerProjectiles = new PlayerProjectiles(world, Events, targets);
        playerProjectiles.System.Combat = new CombatTargets { Enemies = enemies, Corpses = corpses, Aggro = aggro, Rules = catalog.CombatRules };

        // Enemy projectiles (F2.7): Spitter globs, up to 10,000 live.
        var enemyProjectiles = new EnemyProjectiles(world, Events)
        {
            Targets = aggro, Enemies = enemies, Corpses = corpses, Rules = catalog.CombatRules,
        };
        enemies.ProjectileSpawner = enemyProjectiles;
        // Worker threads for data-parallel sim phases (enemy projectile detection, F2.7).
        var workers = WorkerPool.ForMachine();
        Services.Register(workers);
        enemyProjectiles.Workers = workers;
        Services.Register(enemyProjectiles);
        Clock.Register(enemyProjectiles, EnemyProjectiles.TickOrder);
        Debug.AddProvider("Enemy projectiles", "live", () => enemyProjectiles.Count);
        Debug.AddProvider("Enemy projectiles", "dropped", () => enemyProjectiles.Dropped);
        Debug.AddProvider("Enemy projectiles", "mech hits", () => enemyProjectiles.MechHits);
        Debug.AddProvider("Enemy projectiles", "sim ms", () => enemyProjectiles.LastTickMs, "0.000");
        Services.Register(playerProjectiles);
        Clock.Register(new MechWeaponsSystem(mechs, playerProjectiles.Pool), MechWeaponsSystem.TickOrder);
        Clock.Register(playerProjectiles.System, ProjectileSystem.TickOrder);
        Debug.AddProvider("Projectiles", "player live", () => playerProjectiles.Pool.Count);
        Debug.AddProvider("Projectiles", "player dropped", () => playerProjectiles.Pool.Dropped);
        Debug.AddProvider("Projectiles", "impacts total", () => playerProjectiles.System.TotalImpacts);
        Debug.AddProvider("Projectiles", "sim ms", () => playerProjectiles.System.LastTickMs, "0.000");

        // Team points (F3.2): shared pool fed by every kill.
        var points = new TeamPoints(Events, enemyTypes, catalog.EconomyRules);
        Services.Register(points);
        Services.Register(new PointsFeed(Events));
        PointsCommands.Register(dispatcher, points, OS.IsDebugBuild());
        Debug.AddProvider("Points", "balance", () => points.Balance);
        Debug.AddProvider("Points", "earned", () => points.TotalEarned);
        Debug.AddProvider("Points", "spent", () => points.TotalSpent);
        Debug.AddProvider("Points", "earned by p1", () => points.EarnedBy(PeerIds.Host));
        Debug.AddProvider("Points", "earned by turret", () => points.EarnedBy(FobSim.OwnerId));

        // Build grid (F3.3): placement validation for BuildRequests; placeholder structures until F3.4.
        var build = new BuildService(world, flow, Events, catalog.BuildEmplacementTable(), catalog.BuildRules)
        {
            Points = points, Enemies = enemies, Targets = aggro,
        };
        Services.Register(build);
        BuildCommands.Register(dispatcher, build, OS.IsDebugBuild());
        Debug.AddProvider("Build", "structures", () => build.Grid?.Structures.Count ?? 0);

        // Emplacements (F3.4): deploy, turrets, upgrades, sells, destruction.
        var emplacements = new EmplacementSim(build, world, Events)
        {
            Targets = aggro, Flow = flow, Enemies = enemies, Pool = playerProjectiles.Pool, Points = points,
        };
        Services.Register(emplacements);
        Clock.Register(emplacements, EmplacementSim.TickOrder);
        EmplacementCommands.Register(dispatcher, emplacements);
        Debug.AddProvider("Build", "emplacements", () => emplacements.Count);
        enemies.Blockers = emplacements; // F3.5 AttackBlocker
        Debug.AddProvider("Swarm", "attacking blockers", () => enemies.BlockerAttackers);
        Debug.AddProvider("Points", "earned by emplacements", () => points.EarnedByEmplacements);

        // FOB (F3.1): HP, built-in turret; enemies attack it as an aggro target.
        var fobStats = catalog.TryGet<FobDef>("fob.default", out var fobDef) ? fobDef.ToStats() : FobStats.Default;
        var fob = new FobSim(world, Events, fobStats)
        {
            Targets = aggro, Enemies = enemies, Pool = playerProjectiles.Pool, Rules = catalog.CombatRules,
        };
        Services.Register(fob);
        Clock.Register(fob, FobSim.TickOrder);
        Debug.AddProvider("FOB", "hp", () => fob.Hp, "0");
        Debug.AddProvider("FOB", "turret hp", () => fob.TurretHp, "0");
        Debug.AddProvider("FOB", "turret shots", () => fob.TurretShots);
        Debug.AddProvider("FOB", "turret kills", () => kills.KillsBy(FobSim.OwnerId));

        // NPC squads (F4.5): bought with points, ordered from Command View; members are aggro targets.
        var squads = new SquadSim(world, Events, catalog.BuildSquadTable(), catalog.EconomyRules.MaxSquads)
        {
            Targets = aggro, Enemies = enemies, Pool = playerProjectiles.Pool, Points = points, Flow = flow, Fob = fob,
            MechPosition = peer => mechs.TryGet(peer, out var m) && m is MechController mc && GodotObject.IsInstanceValid(mc) ? mc.GlobalPosition : null,
        };
        Services.Register(squads);
        Clock.Register(squads, SquadSim.TickOrder);
        SquadCommands.Register(dispatcher, squads);
        Debug.AddProvider("Squads", "squads", () => squads.Squads.Count);
        Debug.AddProvider("Squads", "members alive", () => squads.MembersAlive);
        Debug.AddProvider("Squads", "path ms", () => squads.LastPathMs, "0.00");

        // Pings (F4.7): attention markers any player places from the mech or Command View.
        var pings = new Bulwark.Sim.Pings.PingSim(world, Events, catalog.PingRules) { Enemies = enemies };
        Services.Register(pings);
        Clock.Register(pings, Bulwark.Sim.Pings.PingSim.TickOrder);
        Bulwark.Sim.Pings.PingCommands.Register(dispatcher, pings);
        Events.Subscribe((in Bulwark.Sim.Pings.PingPlaced e) => _pingFeed.Add(new PingFeedEntry(e.Id, e.Owner, e.Type, e.Point, Time.GetTicksMsec())));
        Debug.AddProvider("Pings", "active", () => pings.Pings.Count);

        // Downed & mission fail (F2.9): all players Downed (or the FOB destroyed, F3.1) → after a 3 s beat the
        // mission fails and the world freezes.
        var mission = new MissionFailWatcher(mechs, Events) { Fob = fob };
        Services.Register(mission);
        Clock.Register(mission, MissionFailWatcher.TickOrder);
        Events.Subscribe<MissionFailed>(OnMissionFailed);
        Debug.AddProvider("Mission", "state", () => (int)mission.State);

        // Mission state machine (F5.1): phases, waves, debrief. Idle (None) unless a MissionRunner loads a mission.
        // Wave spawner (F5.2): plays each wave's spawn groups; ticks just before the mission state machine.
        var spawner = new WaveSpawner(enemies, world, enemyTypes);
        Services.Register(spawner);
        Clock.Register(spawner, WaveSpawner.TickOrder);
        Debug.AddProvider("Mission", "to spawn", () => spawner.Remaining);
        // Bonus objectives (F5.3): hives are lockable, hittable structures; rescue squads; data caches; No-Leak.
        var objectives = new ObjectiveSim(enemies, world, Events) { Squads = squads, Points = points, Fob = fob, Mechs = mechs };
        Services.Register(objectives);
        Clock.Register(objectives, ObjectiveSim.TickOrder);
        targets.Add(objectives);
        playerProjectiles.System.Combat.Structures = objectives;
        var missionSim = new MissionSim(Events) { Enemies = enemies, Points = points, Fob = fob, Emplacements = emplacements, Watcher = mission, Spawner = spawner, Objectives = objectives };
        missionSim.Attach();
        Services.Register(missionSim);
        Clock.Register(missionSim, MissionSim.TickOrder);
        MissionCommands.Register(dispatcher, missionSim, OS.IsDebugBuild());
        Events.Subscribe<MissionVictory>(OnMissionVictory);
        Debug.AddProvider("Mission", "phase", () => (int)missionSim.Phase);
        // F5.6: a mission can lock the debug commands (ids 900–999) host-side, whatever key or client sent them.
        dispatcher.AddGlobalValidator((in CommandContext ctx) =>
            ctx.CommandId >= DebugCommandIdMin && ctx.CommandId <= DebugCommandIdMax && !missionSim.DebugAllowed
                ? CommandResult.Reject(RejectReason.NotPermitted)
                : CommandResult.Ok);
        Debug.AddProvider("Mission", "debug cmds allowed", () => missionSim.DebugAllowed ? 1 : 0);
        Debug.AddProvider("Mission", "wave", () => missionSim.CurrentWave + 1);
        Debug.AddProvider("Mission", "survived s", () => mission.SecondsSurvived, "0.0");

        RegisterCoreStats(transport, dispatcher);

        // Run before every other node's _Process so presentation reads this frame's sim state and Alpha.
        // Default (pausable) process mode: pausing the SceneTree also pauses the sim.
        ProcessPriority = int.MinValue;
    }

    /// <summary>Freeze the world on a mission fail; the fail screen runs while paused (F2.9).</summary>
    private void OnMissionFailed(in MissionFailed e)
    {
        if (IsInsideTree() && FreezeOnFail) GetTree().Paused = true;
    }

    /// <summary>Freeze the world on Victory too (F5.1); the debrief runs while paused.</summary>
    private void OnMissionVictory(in MissionVictory e)
    {
        if (IsInsideTree() && FreezeOnFail) GetTree().Paused = true;
    }

    /// <summary>Tests turn this off to keep the scene running after a fail.</summary>
    public static bool FreezeOnFail { get; set; } = true;

    /// <summary>
    /// Restarts the current mission (F2.9 fail screen): clears the swarm, corpses, projectiles and kill stats,
    /// resets the fail watcher, unpauses and reloads the scene. Host-local mission control, not gameplay intent
    /// (F5.1's state machine and the M6 lobby will own it).
    /// </summary>
    public void RestartMission()
    {
        ResetMissionState();
        GetTree().Paused = false;
        GetTree().ReloadCurrentScene();
    }

    /// <summary>The world reset half of <see cref="RestartMission"/> (no scene reload; tests).</summary>
    public static void ResetMissionState()
    {
        if (Services.TryGet(out EnemySim? e)) e.Clear();
        if (Services.TryGet(out CorpseSim? c)) c.Clear();
        if (Services.TryGet(out PlayerProjectiles? pp)) pp.Pool.Clear();
        if (Services.TryGet(out EnemyProjectiles? ep)) ep.Clear();
        if (Services.TryGet(out KillStats? k)) k.Reset();
        if (Services.TryGet(out MissionFailWatcher? m)) m.Reset();
        if (Services.TryGet(out FobSim? f)) f.Reset();
        if (Services.TryGet(out TeamPoints? p)) p.Reset(p.Rules.StartingPoints);
        if (Services.TryGet(out SquadSim? sq)) sq.Reset();
        if (Services.TryGet(out Bulwark.Sim.Pings.PingSim? pg)) pg.Reset();
        if (Services.TryGet(out WaveSpawner? ws)) ws.Stop();
        if (Services.TryGet(out MissionSim? ms))
        {
            ms.Reset();
            // A loaded mission restarts at the briefing, with the world paused behind it.
            if (ms.Phase == MissionPhase.Briefing && Services.TryGet(out GameClock? clk)) clk.Paused = true;
        }
        _pingFeed.Clear();
        if (Services.TryGet(out EmplacementSim? em)) em.Reset();
        if (Services.TryGet(out BuildService? b)) b.Reset();
    }

    // Build mode for the GDScript UI (F3.3; Command View's build UI replaces it in F4.3).

    // Command View (F4.1): presentation-only tactical view; while active, LocalMechInput sends neutral commands.

    public static bool CommandViewActive { get; set; }

    public void SetCommandViewActive(bool active) => CommandViewActive = active;

    /// <summary>F4.2: tells the host the local pilot's mech should hold and auto-defend (on Command View enter/exit).</summary>
    public void SendHoldMode(bool on) => Services.Get<CommandSender>().Send(new HoldModeCommand { On = (byte)(on ? 1 : 0) });

    public bool IsCommandViewActive() => CommandViewActive;

    /// <summary>Terrain height at (x, z), or 0 without a map.</summary>
    public float SampleHeight(float x, float z) => Services.TryGet(out SimWorld? w) && w.HeightField is { } hf ? hf.Sample(x, z) : 0f;

    /// <summary>Map XZ bounds [min_x, min_z, max_x, max_z] from the heightfield.</summary>
    public Godot.Collections.Array GetMapBounds()
    {
        if (!Services.TryGet(out SimWorld? w) || w.HeightField is not { } hf) return new Godot.Collections.Array { -150f, -150f, 150f, 150f };
        return new Godot.Collections.Array { hf.OriginX, hf.OriginZ, hf.OriginX + hf.Spacing * (hf.Width - 1), hf.OriginZ + hf.Spacing * (hf.Depth - 1) };
    }

    /// <summary>Player mechs for map markers: [peer, position, ap, max_ap, downed] rows.</summary>
    public Godot.Collections.Array GetPlayerMarkers()
    {
        var rows = new Godot.Collections.Array();
        if (!Services.TryGet(out MechRegistry? reg)) return rows;
        foreach (var m in reg.All)
            if (m is MechController mc && GodotObject.IsInstanceValid(mc))
                rows.Add(new Godot.Collections.Array { mc.PeerId, mc.GlobalPosition, mc.GetAP(), mc.GetMaxAP(), mc.IsMechDowned() });
        return rows;
    }

    public Godot.Collections.Array GetSpawnPoints()
    {
        var rows = new Godot.Collections.Array();
        if (Services.TryGet(out SimWorld? w)) foreach (var p in w.SpawnPoints) rows.Add(p);
        return rows;
    }

    public int GetBuildableCount() => Services.TryGet(out BuildService? b) ? b.Buildables.Count : 0;

    /// <summary>{id, name, size_x, size_z, cost, height} for buildable <paramref name="index"/>.</summary>
    public Godot.Collections.Dictionary GetBuildableInfo(int index)
    {
        var d = new Godot.Collections.Dictionary();
        if (!Services.TryGet(out BuildService? b) || index < 0 || index >= b.Buildables.Count) return d;
        var s = b.Buildables[index];
        d["id"] = s.Id;
        d["name"] = s.DisplayName;
        d["size_x"] = s.FootprintX;
        d["size_z"] = s.FootprintZ;
        d["cost"] = s.Cost;
        d["height"] = s.Height;
        d["kind"] = (int)s.Kind;
        d["range"] = s.TierCount > 0 ? s.Tiers![0].Range : 0f;
        return d;
    }

    /// <summary>Where a ray from <paramref name="from"/> along <paramref name="dir"/> meets the terrain (within 600 m), or null.</summary>
    public Variant RaycastTerrain(Vector3 from, Vector3 dir)
    {
        if (!Services.TryGet(out SimWorld? w) || w.HeightField is not { } hf || dir.LengthSquared() < 1e-8f) return default;
        var to = from + dir.Normalized() * 600f;
        return hf.IntersectSegment(from, to, out float t) ? from + (to - from) * t : default;
    }

    /// <summary>
    /// Placement preview at <paramref name="point"/>: {valid, reason, cx, cy, cz, size_i, size_j, anchor_i, anchor_j,
    /// cost, cell}. The same checks the host runs on the <see cref="BuildRequest"/>.
    /// </summary>
    public Godot.Collections.Dictionary PreviewBuild(int index, Vector3 point, int rotation)
    {
        var d = new Godot.Collections.Dictionary();
        if (!Services.TryGet(out BuildService? b) || b.Grid is not { } grid) { d["valid"] = false; d["reason"] = "No build grid"; return d; }
        var r = b.Preview(index, point, rotation & 3);
        d["valid"] = r.Ok;
        d["reason"] = ReasonText(r.Reason);
        d["cx"] = r.Centre.X;
        d["cy"] = r.Centre.Y;
        d["cz"] = r.Centre.Z;
        d["size_i"] = r.SizeI;
        d["size_j"] = r.SizeJ;
        d["anchor_i"] = r.AnchorI;
        d["anchor_j"] = r.AnchorJ;
        d["cost"] = index >= 0 && index < b.Buildables.Count ? b.Buildables[index].Cost : 0;
        d["cell"] = grid.Grid.CellSize;
        return d;
    }

    public static string ReasonText(PlacementReason r) => r switch
    {
        PlacementReason.Ok => "",
        PlacementReason.OutOfBounds => "Out of bounds",
        PlacementReason.OutsideZone => "Outside build zone",
        PlacementReason.Blocked => "Blocked",
        PlacementReason.Overlap => "Overlaps a structure",
        PlacementReason.TooSteep => "Too steep",
        PlacementReason.Uneven => "Uneven ground",
        PlacementReason.Occupied => "Occupied",
        PlacementReason.NotEnoughPoints => "Not enough points",
        _ => r.ToString(),
    };

    /// <summary>Zone-cell centres within <paramref name="radius"/> of <paramref name="point"/>, as [x, y, z] rows (grid draw).</summary>
    public Godot.Collections.Array GetZoneCellsNear(Vector3 point, float radius)
    {
        var rows = new Godot.Collections.Array();
        if (!Services.TryGet(out BuildService? b) || b.Grid is not { } grid || !Services.TryGet(out SimWorld? w) || w.HeightField is not { } hf) return rows;
        var g = grid.Grid;
        int i0 = g.ColumnOf(point.X - radius), i1 = g.ColumnOf(point.X + radius);
        int j0 = g.RowOf(point.Z - radius), j1 = g.RowOf(point.Z + radius);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                if (!grid.ZoneMask[g.Index(i, j)]) continue;
                float x = g.CenterX(i), z = g.CenterZ(j);
                if ((x - point.X) * (x - point.X) + (z - point.Z) * (z - point.Z) > radius * radius) continue;
                rows.Add(new Godot.Collections.Array { x, hf.Sample(x, z), z });
            }
        return rows;
    }

    public void SendBuildRequest(int index, int anchorI, int anchorJ, int rotation) =>
        Services.Get<CommandSender>().Send(new BuildRequest
        {
            TypeIndex = (ushort)Math.Clamp(index, 0, ushort.MaxValue),
            AnchorI = (ushort)Math.Clamp(anchorI, 0, ushort.MaxValue),
            AnchorJ = (ushort)Math.Clamp(anchorJ, 0, ushort.MaxValue),
            Rotation = (byte)(rotation & 3),
        });

    /// <summary>
    /// The emplacement under world point (x, z) for the build-mode info label (F3.4): {id, name, tier (1-based),
    /// hp, max_hp, upgrade_cost (−1 at max), sell_value, deploying}; empty if none.
    /// </summary>
    public Godot.Collections.Dictionary GetStructureInfoAt(Vector3 point)
    {
        var d = new Godot.Collections.Dictionary();
        if (!Services.TryGet(out BuildService? b) || b.Grid?.StructureAt(point.X, point.Z) is not { } s) return d;
        if (!Services.TryGet(out EmplacementSim? sim) || sim.Get(s.Id) is not { } e) return d;
        d["id"] = e.Id;
        d["name"] = e.Stats.DisplayName;
        d["tier"] = e.Tier + 1;
        d["hp"] = e.Hp;
        d["max_hp"] = e.MaxHp;
        d["upgrade_cost"] = e.NextUpgradeCost;
        d["sell_value"] = sim.SellValue(e);
        d["deploying"] = !e.Deployed;
        d["kind"] = (int)e.Stats.Kind;
        d["range"] = e.TierStats.Range;
        d["rate"] = e.TierStats.FireInterval > 0f ? 1f / e.TierStats.FireInterval : 0f;
        d["damage"] = e.TierStats.Damage;
        d["kills"] = Services.TryGet(out KillStats? ks) ? ks.KillsBy(EmplacementSim.SourceIdOf(e.Id)) : 0;
        if (e.NextUpgradeCost >= 0)
        {
            var n = e.Stats.Tiers![e.Tier + 1];
            d["next_range"] = n.Range;
            d["next_rate"] = n.FireInterval > 0f ? 1f / n.FireInterval : 0f;
            d["next_damage"] = n.Damage;
            d["next_hp"] = n.Hp;
        }
        d["cx"] = e.Centre.X;
        d["cy"] = e.Centre.Y;
        d["cz"] = e.Centre.Z;
        d["size_i"] = e.SizeI;
        d["size_j"] = e.SizeJ;
        d["cell"] = sim.CellSize;
        return d;
    }

    /// <summary>
    /// Render state of an emplacement (F3.4 view): {exists, deploy (0 → 1), tier (1-based), hp_frac, yaw, pitch, kind}.
    /// </summary>
    public Godot.Collections.Dictionary GetEmplacementVisual(int id)
    {
        var d = new Godot.Collections.Dictionary { ["exists"] = false };
        if (!Services.TryGet(out EmplacementSim? sim) || sim.Get(id) is not { } e) return d;
        d["exists"] = true;
        d["deploy"] = e.Stats.DeploySeconds > 0f ? 1f - Math.Clamp(e.DeployLeft / e.Stats.DeploySeconds, 0f, 1f) : 1f;
        d["tier"] = e.Tier + 1;
        d["hp_frac"] = e.MaxHp > 0f ? e.Hp / e.MaxHp : 0f;
        d["yaw"] = e.Brain?.Yaw ?? 0f;
        d["pitch"] = e.Brain?.Pitch ?? 0f;
        d["kind"] = (int)e.Stats.Kind;
        return d;
    }

    // NPC squads for the Command View UI (F4.5).

    /// <summary>Squad types as [index, name, cost, members] rows.</summary>
    public Godot.Collections.Array GetSquadTypes()
    {
        var rows = new Godot.Collections.Array();
        if (!Services.TryGet(out SquadSim? sim)) return rows;
        for (int i = 0; i < sim.Types.Count; i++)
        {
            var t = sim.Types[i];
            rows.Add(new Godot.Collections.Array { i, t.DisplayName, t.Cost, t.Members });
        }
        return rows;
    }

    public int GetSquadCount() => Services.TryGet(out SquadSim? sim) ? sim.Squads.Count : 0;

    public int GetSquadCap() => Services.TryGet(out SquadSim? sim) ? sim.MaxSquads : 0;

    /// <summary>Live squads as [id, name, owner, alive, members, centroid, order kind, order point, radius] rows.</summary>
    public Godot.Collections.Array GetSquads()
    {
        var rows = new Godot.Collections.Array();
        if (!Services.TryGet(out SquadSim? sim)) return rows;
        foreach (var sq in sim.Squads)
        {
            var c = Vector3.Zero;
            int n = 0;
            foreach (int m in sq.Members) if (sim.Alive[m]) { c += sim.Position[m]; n++; }
            if (n > 0) c /= n;
            var t = sim.Types[sq.TypeIndex];
            rows.Add(new Godot.Collections.Array { sq.Id, t.DisplayName, sq.Owner, sq.Alive, t.Members, c, (int)sq.Order, sq.OrderPoint, sq.OrderRadius });
        }
        return rows;
    }

    public void SendBuySquad(int typeIndex) => Services.Get<CommandSender>().Send(new BuySquadRequest { TypeIndex = (ushort)Math.Clamp(typeIndex, 0, ushort.MaxValue) });

    /// <summary>Orders squads (ids) — kind: 0 Move, 1 HoldArea, 2 Follow, 3 Guard, 4 Retreat.</summary>
    public void SendSquadOrder(Godot.Collections.Array ids, int kind, Vector3 point, float radius, int targetId)
    {
        Span<int> buf = stackalloc int[SquadOrderCommand.MaxSquads];
        int n = Math.Min(ids.Count, SquadOrderCommand.MaxSquads);
        for (int i = 0; i < n; i++) buf[i] = ids[i].AsInt32();
        var cmd = new SquadOrderCommand { Kind = (SquadOrderKind)kind, Point = point, Radius = radius, TargetId = targetId };
        cmd.SetIds(buf[..n]);
        Services.Get<CommandSender>().Send(cmd);
    }

    /// <summary>Peer id of a mech within <paramref name="radius"/> of <paramref name="point"/> (XZ), or −1.</summary>
    public int GetMechAt(Vector3 point, float radius)
    {
        if (!Services.TryGet(out MechRegistry? reg)) return -1;
        foreach (var m in reg.All)
            if (m is MechController mc && GodotObject.IsInstanceValid(mc) && new Vector2(mc.GlobalPosition.X - point.X, mc.GlobalPosition.Z - point.Z).Length() <= radius)
                return mc.PeerId;
        return -1;
    }

    /// <summary>Aggro target id of an emplacement under the point, or the FOB if the point is on its footprint; 0 if none.</summary>
    public int GetGuardTargetAt(Vector3 point)
    {
        if (Services.TryGet(out BuildService? b) && b.Grid?.StructureAt(point.X, point.Z) is { } s
            && Services.TryGet(out EmplacementSim? em) && em.Get(s.Id) is { } e)
            return e.Target.TargetId;
        if (Services.TryGet(out FobSim? fob) && fob.Active
            && AggroGeometry.CoreDistance(fob.Position, fob.Stats.HalfExtents, point) < 3f)
            return FobSim.FobTargetId;
        return 0;
    }

    public void SendUpgradeRequest(int structureId) => Services.Get<CommandSender>().Send(new UpgradeRequest { StructureId = structureId });

    public void SendSellRequest(int structureId) => Services.Get<CommandSender>().Send(new SellRequest { StructureId = structureId });

    /// <summary>X in build mode (debug): removes the structure under <paramref name="point"/>.</summary>
    public void SendDebugRemoveStructure(Vector3 point) =>
        Services.Get<CommandSender>().Send(new DebugRemoveStructureCommand { X = point.X, Z = point.Z });

    // Team points for the GDScript HUD (F3.2).

    public int GetPoints() => Services.TryGet(out TeamPoints? p) ? p.Balance : 0;

    /// <summary>Milliseconds since the team pool last changed (−1 = never).</summary>
    public double GetMsSincePointsChanged() =>
        Services.TryGet(out PointsFeed? f) && f.LastChange != 0 ? System.Diagnostics.Stopwatch.GetElapsedTime(f.LastChange).TotalMilliseconds : -1.0;

    /// <summary>The peer's own kill awards in the last <paramref name="maxAgeMs"/>: [x, y, z, amount, age_ms] rows, newest first.</summary>
    public Godot.Collections.Array GetRecentOwnPointGains(int peerId, double maxAgeMs)
    {
        var rows = new Godot.Collections.Array();
        if (!Services.TryGet(out PointsFeed? feed)) return rows;
        Span<(Vector3 Position, int Amount, double AgeMs)> buf = stackalloc (Vector3, int, double)[32];
        int n = feed.Recent(peerId, maxAgeMs, buf);
        for (int i = 0; i < n; i++)
            rows.Add(new Godot.Collections.Array { buf[i].Position.X, buf[i].Position.Y, buf[i].Position.Z, buf[i].Amount, buf[i].AgeMs });
        return rows;
    }

    /// <summary>F12 (debug): +1,000 team points through a <see cref="DebugPointsCommand"/>.</summary>
    public void SendDebugPoints() => Services.Get<CommandSender>().Send(new DebugPointsCommand { Amount = 1000 });

    // FOB state for the GDScript HUD (F3.1).

    public float GetFobHp() => Services.TryGet(out FobSim? f) && f.Active ? f.Hp : 0f;

    public float GetFobMaxHp() => Services.TryGet(out FobSim? f) && f.Active ? f.Stats.MaxHp : 0f;

    public float GetFobTurretHp() => Services.TryGet(out FobSim? f) && f.Active ? f.TurretHp : 0f;

    public float GetFobTurretMaxHp() => Services.TryGet(out FobSim? f) ? f.Stats.TurretHp : 0f;

    public Vector3 GetFobPosition() => Services.TryGet(out FobSim? f) ? f.Position : Vector3.Zero;

    /// <summary>Sim milliseconds since the FOB last took damage (−1 = never / no FOB).</summary>
    public double GetMsSinceFobDamaged() =>
        Services.TryGet(out FobSim? f) && f.Active && !double.IsInfinity(f.SecondsSinceDamaged) ? f.SecondsSinceDamaged * 1000.0 : -1.0;

    /// <summary>0 = running, 1 = fail pending (all Downed), 2 = failed.</summary>
    // ---- Mission flow (F5.1) ----

    /// <summary>Debug command id range (CommandCatalog: 900+).</summary>
    public const ushort DebugCommandIdMin = 900, DebugCommandIdMax = 999;

    /// <summary>F5.6: whether gameplay debug commands are accepted (false in a mission that locks them).</summary>
    public bool GetDebugCommandsAllowed() => !Services.TryGet(out MissionSim? sim) || sim.DebugAllowed;

    /// <summary>Loads a mission (MissionRunner): Briefing with the clock paused.</summary>
    public bool LoadMission(string id)
    {
        var catalog = Services.Get<Bulwark.Data.DefCatalog>();
        if (!Services.TryGet(out MissionSim? sim) || !catalog.TryGet<Bulwark.Data.MissionDef>(id, out var def))
        {
            GD.PushError($"Mission '{id}' not found.");
            return false;
        }
        var stats = def.ToStats();
        // F5.2: every group's enemy and spawn point must exist on this map, or the mission is refused.
        var world = Services.Get<SimWorld>();
        var problems = stats.CheckRefs(e => catalog.TryGet<Bulwark.Data.EnemyDef>(e, out _), world.SpawnPointIds,
            marker => world.ObjectiveMarkers.ContainsKey(marker), sq => catalog.TryGet<Bulwark.Data.DefBase>(sq, out _));
        if (problems.Count > 0)
        {
            GD.PushError($"Mission '{id}' refused: {string.Join(" ", problems)}");
            return false;
        }
        sim.Load(stats);
        Clock.Paused = true;
        return true;
    }

    /// <summary>0 None, 1 Briefing, 2 Prep, 3 Wave, 4 Intermission, 5 Victory, 6 Defeat.</summary>
    public int GetMissionPhase() => Services.TryGet(out MissionSim? sim) ? (int)sim.Phase : 0;

    /// <summary>Briefing → Prep (host-local mission control): unpauses the clock.</summary>
    public void DeployMission()
    {
        if (!Services.TryGet(out MissionSim? sim) || !sim.Deploy()) return;
        Clock.Paused = false;
    }

    public void SendMissionReady() => Services.Get<CommandSender>().Send(new MissionReadyCommand());

    public void SendDebugMission(int action) => Services.Get<CommandSender>().Send(new DebugMissionCommand { Action = (byte)Math.Clamp(action, 0, 255) });

    public float GetPhaseTimeLeft() => Services.TryGet(out MissionSim? sim) ? sim.PhaseTimeLeft : 0f;

    /// <summary>[current wave (1-based, 0 before the first), total waves, cleared, remaining (alive + to spawn)].</summary>
    public Godot.Collections.Array GetWaveInfo() =>
        Services.TryGet(out MissionSim? sim)
            ? new Godot.Collections.Array { sim.CurrentWave + 1, sim.WaveCount, sim.WavesCleared, sim.WaveRemaining }
            : new Godot.Collections.Array { 0, 0, 0, 0 };

    /// <summary>Bitmask of spawn points with a group spawning from them right now (F5.2, Command View pulse).</summary>
    public long GetSpawnActivity() => Services.TryGet(out WaveSpawner? s) ? (long)s.ActivePoints : 0L;

    /// <summary>Briefing data: name, description, waves, enemies (display names), starting points, auto-deploy seconds.</summary>
    public Godot.Collections.Dictionary GetMissionInfo()
    {
        var d = new Godot.Collections.Dictionary();
        if (!Services.TryGet(out MissionSim? sim) || sim.Mission is not { } m) return d;
        var names = new Godot.Collections.Array();
        var catalog = Services.Get<Bulwark.Data.DefCatalog>();
        foreach (var id in m.EnemyIds) names.Add(catalog.TryGet<Bulwark.Data.DefBase>(id, out var e) && e.DisplayName != "" ? e.DisplayName : id);
        d["name"] = m.DisplayName;
        d["description"] = m.Description;
        d["waves"] = m.Waves.Length;
        d["enemies"] = names;
        d["starting_points"] = Services.TryGet(out TeamPoints? p) ? p.Balance : 0;
        d["auto_deploy"] = m.BriefingAutoDeploySeconds;
        var objs = new Godot.Collections.Array();
        foreach (var o in m.Objectives)
            objs.Add(new Godot.Collections.Array { (int)o.Kind, o.DisplayName, o.Description, o.RewardPoints, o.RewardCredits, o.SecretUnlockId != "" });
        d["objectives"] = objs;
        return d;
    }

    /// <summary>Debrief: result, cause, waves, kills, earned per player, FOB HP %, time, payout lines [label, credits], total.</summary>
    public Godot.Collections.Dictionary GetDebrief()
    {
        var d = new Godot.Collections.Dictionary();
        if (!Services.TryGet(out MissionSim? sim) || sim.Mission is null) return d;
        d["victory"] = sim.Phase == MissionPhase.Victory;
        d["cause"] = sim.Cause;
        d["waves_cleared"] = sim.WavesCleared;
        d["waves"] = sim.WaveCount;
        d["kills"] = Services.TryGet(out KillStats? k) ? k.Total : 0;
        d["fob_hp"] = sim.FobHpFractionAtEnd;
        d["seconds"] = sim.MissionSeconds;
        var earned = new Godot.Collections.Array();
        if (Services.TryGet(out TeamPoints? pts) && Services.TryGet(out MechRegistry? mechs))
            foreach (var m in mechs.All)
                if (m is MechController mc) earned.Add(new Godot.Collections.Array { mc.PeerId, pts.EarnedBy(mc.PeerId) + pts.EarnedViaOwned(mc.PeerId) });
        d["earned"] = earned;
        var lines = sim.Payout();
        var rows = new Godot.Collections.Array();
        foreach (var l in lines) rows.Add(new Godot.Collections.Array { l.Label, l.Credits });
        d["payout"] = rows;
        d["payout_total"] = MissionPayout.Total(lines);
        // F5.3: each objective's outcome; secret unlocks earned (victory only, granted from M7).
        var objs = new Godot.Collections.Array();
        var unlocks = new Godot.Collections.Array();
        if (Services.TryGet(out ObjectiveSim? os))
            foreach (var o in os.Objectives)
            {
                bool done = o.Status == ObjectiveStatus.Complete;
                objs.Add(new Godot.Collections.Array { o.Stats.DisplayName, (int)o.Status, done ? o.Stats.RewardPoints : 0, done && (bool)d["victory"] ? o.Stats.RewardCredits : 0 });
                if (done && (bool)d["victory"] && o.Stats.SecretUnlockId != "") unlocks.Add(o.Stats.SecretUnlockId);
            }
        d["objectives"] = objs;
        d["unlocks"] = unlocks;
        return d;
    }

    /// <summary>Objectives (F5.3): [kind, name, status, progress, position, hp fraction, reward points, reward credits, unlock?, rescuer].</summary>
    public Godot.Collections.Array GetObjectives()
    {
        var rows = new Godot.Collections.Array();
        if (!Services.TryGet(out ObjectiveSim? os)) return rows;
        foreach (var o in os.Objectives)
        {
            float hp = o.Stats.Kind == ObjectiveKind.Hive && o.Stats.HiveHp > 0f ? o.Hp / o.Stats.HiveHp : 0f;
            var pos = o.Position;
            if (o.Stats.Kind == ObjectiveKind.Rescue && Services.TryGet(out SquadSim? sq) && sq.Get(o.SquadId) is { } s) pos = s.Anchor;
            rows.Add(new Godot.Collections.Array
            {
                (int)o.Stats.Kind, o.Stats.DisplayName, (int)o.Status, o.Progress, pos, hp,
                o.Stats.RewardPoints, o.Stats.RewardCredits, o.Stats.SecretUnlockId != "", o.Rescuer,
            });
        }
        return rows;
    }

    // ---- HUD v2 (F5.5) ----

    private readonly Bulwark.Presentation.RadarSnapshot _radar = new();
    private ulong _radarFrame;
    private Godot.Collections.Dictionary? _radarCache;
    private readonly Godot.Collections.Dictionary _radarDict = new();
    private Vector2[] _routeBuf = Array.Empty<Vector2>();
    private ulong _routeMsec;
    private Vector3 _routeCentre;

    /// <summary>Wall time of the last radar binning, ms (bench/tests).</summary>
    public double LastRadarMs { get; private set; }

    /// <summary>Wall time of the last radar route-arrow rebuild, ms (bench).</summary>
    public double LastRouteBuildMs { get; private set; }

    /// <summary>
    /// Radar contacts around <paramref name="centre"/> rotated by the viewer's yaw (radar space: x right, y down,
    /// metres): dots + kinds (0 melee, 1 ranged, 2 hive guard), blobs (x, y, count) where crowded, route arrow
    /// segments (pairs, cached 0.5 s), and how many enemies are in range. Rebinned at most once per frame.
    /// </summary>
    public Godot.Collections.Dictionary GetRadar(Vector3 centre, float yaw, float range)
    {
        ulong frame = Engine.GetProcessFrames();
        if (_radarCache is not null && frame == _radarFrame) return _radarCache;
        _radarFrame = frame;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (Services.TryGet(out EnemySim? enemies)) _radar.Update(enemies, centre, yaw, range);
        // Spans straight into packed arrays: no managed garbage per frame.
        _radarDict["dots"] = Variant.CreateFrom(new Span<Vector2>(_radar.Dots, 0, _radar.DotCount));
        _radarDict["dot_kinds"] = Variant.CreateFrom(new Span<byte>(_radar.DotKinds, 0, _radar.DotCount));
        _radarDict["blobs"] = Variant.CreateFrom(new Span<Vector3>(_radar.Blobs, 0, _radar.BlobCount));
        _radarDict["in_range"] = _radar.InRange;
        int routeCount = RadarRoutes(centre, yaw, range);
        _radarDict["routes"] = Variant.CreateFrom(new Span<Vector2>(_routeRadar, 0, routeCount));
        LastRadarMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        _radarCache = _radarDict;
        return _radarDict;
    }

    /// <summary>Flow-field route arrows (start, end pairs in radar space) on a 16 m lattice; recomputed every 0.5 s
    /// or after moving 8 m, rotated every call.</summary>
    private Vector2[] _routeRadar = Array.Empty<Vector2>();

    private int RadarRoutes(Vector3 centre, float yaw, float range)
    {
        const float Step = 16f, Len = 6f;
        if (!Services.TryGet(out SimWorld? w) || w.Flow is not { } flow) return 0;
        ulong now = Time.GetTicksMsec();
        // World-space arrows are cached; rotation into radar space is cheap.
        if (now - _routeMsec > 500 || centre.DistanceTo(_routeCentre) > 8f || _routeBuf.Length == 0)
        {
            long rt0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _routeMsec = now;
            _routeCentre = centre;
            var world = new System.Collections.Generic.List<Vector2>(256);
            float x0 = MathF.Floor((centre.X - range) / Step) * Step, z0 = MathF.Floor((centre.Z - range) / Step) * Step;
            for (float z = z0; z <= centre.Z + range; z += Step)
                for (float x = x0; x <= centre.X + range; x += Step)
                {
                    float dx = x - centre.X, dz = z - centre.Z;
                    if (dx * dx + dz * dz > range * range) continue;
                    if (flow.IsSolidAt(x, z) || !flow.SampleDirection(x, z, out float ux, out float uz)) continue;
                    world.Add(new Vector2(x, z));
                    world.Add(new Vector2(x + ux * Len, z + uz * Len));
                }
            _routeBuf = world.ToArray();
            LastRouteBuildMs = System.Diagnostics.Stopwatch.GetElapsedTime(rt0).TotalMilliseconds;
        }
        if (_routeRadar.Length < _routeBuf.Length) _routeRadar = new Vector2[_routeBuf.Length];
        for (int i = 0; i < _routeBuf.Length; i++)
            _routeRadar[i] = Bulwark.Presentation.RadarSnapshot.ToRadar(centre, yaw, new Vector3(_routeBuf[i].X, 0f, _routeBuf[i].Y));
        return _routeBuf.Length;
    }

    /// <summary>Emplacements for the radar: [centre, kind (0 turret, 1 barricade), deployed].</summary>
    public Godot.Collections.Array GetEmplacementMarkers()
    {
        var rows = new Godot.Collections.Array();
        if (!Services.TryGet(out EmplacementSim? sim)) return rows;
        foreach (var e in sim.All)
            if (e.Alive) rows.Add(new Godot.Collections.Array { e.Centre, e.Stats.Kind == EmplacementKind.Turret ? 0 : 1, e.Deployed });
        return rows;
    }

    /// <summary>Other players' mechs (ally markers): [peer, position, AP, max AP, downed, name].</summary>
    public Godot.Collections.Array GetAllyMechs()
    {
        var rows = new Godot.Collections.Array();
        if (!Services.TryGet(out MechRegistry? reg)) return rows;
        int local = GetLocalPeer();
        foreach (var kv in reg.ByPeer)
        {
            if (kv.Key == local) continue;
            float ap = 0f, maxAp = 1f;
            if (kv.Value is MechController mc && GodotObject.IsInstanceValid(mc)) { ap = mc.GetAP(); maxAp = mc.GetMaxAP(); }
            else if (kv.Value is IAllyStatus st) { ap = st.AllyAP; maxAp = st.AllyMaxAP; }
            bool downed = kv.Value is IDownable { IsDowned: true };
            rows.Add(new Godot.Collections.Array { kv.Key, kv.Value.WorldPosition, ap, maxAp, downed, $"P{kv.Key}" });
        }
        return rows;
    }

    /// <summary>Sim seconds since the mission deployed (0 without a mission).</summary>
    public double GetMissionSeconds() => Services.TryGet(out MissionSim? sim) ? sim.MissionSeconds : 0;

    /// <summary>Spawn point enabled flags (F5.3: a destroyed hive removes one).</summary>
    public Godot.Collections.Array GetSpawnEnabled()
    {
        var rows = new Godot.Collections.Array();
        if (Services.TryGet(out SimWorld? w)) foreach (bool e in w.SpawnPointEnabled) rows.Add(e);
        return rows;
    }

    public int GetMissionState() => Services.TryGet(out MissionFailWatcher? m) ? (int)m.State : 0;

    public float GetFailCountdown() => Services.TryGet(out MissionFailWatcher? m) ? m.CountdownLeft : 0f;

    public double GetSecondsSurvived() => Services.TryGet(out MissionFailWatcher? m) ? m.SecondsSurvived : 0;

    public string GetFailCause() => Services.TryGet(out MissionFailWatcher? m) ? m.Cause : "";

    /// <summary>F10 / F11 (debug): down or fully repair the local mech through a <see cref="DebugMechCommand"/>.</summary>
    public void SendDebugMech(int action) =>
        Services.Get<CommandSender>().Send(new DebugMechCommand { Action = (DebugMechAction)action });

    public override void _Process(double delta)
    {
        Clock.Advance(delta);
        _simMs.Add(Clock.LastAdvanceMs);
    }

    private void RegisterCoreStats(INetTransport transport, CommandDispatcher dispatcher)
    {
        Debug.AddProvider("Sim", "tick", () => Clock.Tick);
        Debug.AddProvider("Sim", "ticks this frame", () => Clock.LastAdvanceTicks);
        Debug.AddProvider("Sim", "ms/frame avg", () => _simMs.Average, "0.000");
        Debug.AddProvider("Sim", "ms/frame max", () => _simMs.Max, "0.000");
        Debug.AddProvider("Sim", "dropped s", () => Clock.DroppedTime, "0.00");
        Debug.AddProvider("Commands", "accepted", () => dispatcher.AcceptedCount);
        Debug.AddProvider("Commands", "rejected", () => dispatcher.RejectedCount);
        if (transport is LoopbackTransport loopback)
        {
            Debug.AddProvider("Net", "packets sent", () => loopback.PacketsSent);
            Debug.AddProvider("Net", "bytes sent", () => loopback.BytesSent, "N0");
        }
    }

    // ---- GDScript-facing accessors (UI/debug glue reads these through the autoload) ----

    /// <summary>
    /// Debug swarm control for the F6/F7 keys: sends a <see cref="DebugSwarmCommand"/> through the command
    /// pipeline (1 = spawn burst of <paramref name="count"/>, 2 = clear). The host rejects it in release builds.
    /// </summary>
    /// <summary>Average live enemy position (debug/screenshots), or the origin if there are none.</summary>
    public Vector3 GetEnemyCentroid()
    {
        if (!Services.TryGet(out EnemySim? e) || e.Count == 0) return Vector3.Zero;
        var sum = Vector3.Zero;
        for (int i = 0; i < e.Count; i++) sum += e.Position[e.ActiveSlot(i)];
        return sum / e.Count;
    }

    /// <summary>Average corpse position (debug/screenshots), or the origin if there are none.</summary>
    public Vector3 GetCorpseCentroid()
    {
        if (!Services.TryGet(out CorpseSim? c) || c.Count == 0) return Vector3.Zero;
        var sum = Vector3.Zero;
        for (int i = 0; i < c.Count; i++) sum += c.Position[c.ActiveSlot(i)];
        return sum / c.Count;
    }

    /// <summary>
    /// Recent hits on a mech for the HUD (F2.6): an array of [from_x, from_z, amount, age_ms] arrays, newest first,
    /// at most 1 s old. from = unit direction attacker → mech in world XZ.
    /// </summary>
    public Godot.Collections.Array GetRecentDamage(int peerId)
    {
        var rows = new Godot.Collections.Array();
        if (!Services.TryGet(out DamageFeed? feed)) return rows;
        Span<(Vector3 From, float Amount, double AgeMs)> buf = stackalloc (Vector3, float, double)[8];
        int n = feed.Recent(peerId, 1000.0, buf);
        for (int i = 0; i < n; i++)
            rows.Add(new Godot.Collections.Array { buf[i].From.X, buf[i].From.Z, buf[i].Amount, buf[i].AgeMs });
        return rows;
    }

    /// <summary>Total enemies killed (HUD).</summary>
    public int GetKills() => Services.TryGet(out KillStats? k) ? k.Total : 0;

    /// <summary>Milliseconds since the peer's shots last hit an enemy or corpse (HUD hit-confirm; −1 = never).</summary>
    public double GetMsSinceLastHit(int peerId) =>
        Services.TryGet(out KillStats? k) && k.MsSinceLastHit(peerId) is var ms && !double.IsInfinity(ms) ? ms : -1.0;

    /// <summary>F8 (debug): toggles the flow-field test wall through a <see cref="DebugFlowWallCommand"/>.</summary>
    public void SendDebugFlowWall() => Services.Get<CommandSender>().Send(new DebugFlowWallCommand { Toggle = 1 });

    public void SendDebugSwarm(int action, int count) => SendDebugSwarmKind(action, count, 0);

    /// <summary>Debug swarm spawn of a given kind (0 = Skitter, 1 = Spitter).</summary>
    public void SendDebugSwarmKind(int action, int count, int kind) =>
        Services.Get<CommandSender>().Send(new DebugSwarmCommand
        {
            Action = (DebugSwarmAction)action, Count = (ushort)Math.Clamp(count, 0, 65535), Kind = (byte)Math.Clamp(kind, 0, 255),
        });

    /// <summary>The local pilot's mech (single player: the host's), or null. Used by the HUD.</summary>
    // ---- Pings (F4.7) ----

    private readonly record struct PingFeedEntry(int Id, int Owner, Bulwark.Sim.Pings.PingType Type, Vector3 Point, ulong TimeMs);

    private static readonly System.Collections.Generic.List<PingFeedEntry> _pingFeed = new();

    /// <summary>True while the ping wheel is open (mouse look is suppressed).</summary>
    public static bool PingWheelOpen { get; set; }

    public void SetPingWheelOpen(bool on) => PingWheelOpen = on;

    public int GetLocalPeer() => Services.TryGet(out INetTransport? t) ? t.LocalPeerId : PeerIds.Host;

    /// <summary>
    /// Resolves a ray (camera through crosshair or cursor) to a ping target — the nearest of terrain, static props
    /// and enemy bodies — and sends a <see cref="Bulwark.Sim.Pings.PingRequest"/>. A hit enemy attaches the ping.
    /// Returns false when the ray hits nothing within 600 m.
    /// </summary>
    public bool SendPingRay(Vector3 from, Vector3 dir, int type)
    {
        if (!Services.TryGet(out SimWorld? w) || dir.LengthSquared() < 1e-8f) return false;
        var to = from + dir.Normalized() * 600f;
        float best = float.MaxValue;
        if (w.HeightField is { } hf && hf.IntersectSegment(from, to, out float t)) best = t;
        if (w.Statics is { } st && st.Raycast(from, to, out var sp, out _))
            best = MathF.Min(best, (sp - from).Length() / (to - from).Length());
        ushort enemy = 0;
        if (Services.TryGet(out EnemySim? es) && es.RaycastEnemies(from, best < float.MaxValue ? from + (to - from) * best : to, out int slot, out float et))
        {
            float tt = best < float.MaxValue ? et * best : et;
            if (tt <= best) { best = tt; enemy = es.NetId[slot]; }
        }
        if (best == float.MaxValue) return false;
        SendPing(type, from + (to - from) * best, enemy);
        return true;
    }

    public void SendPing(int type, Vector3 point, int enemyNetId = 0) =>
        Services.Get<CommandSender>().Send(new Bulwark.Sim.Pings.PingRequest
        {
            Type = (Bulwark.Sim.Pings.PingType)Math.Clamp(type, 0, 255), Point = point, EnemyNetId = (ushort)Math.Clamp(enemyNetId, 0, 65535),
        });

    public void SendPingRemove(int id) => Services.Get<CommandSender>().Send(new Bulwark.Sim.Pings.PingRemoveRequest { PingId = id });

    /// <summary>Live pings as [id, owner, type, point, attached, killed, age, life] rows.</summary>
    public Godot.Collections.Array GetPings()
    {
        var rows = new Godot.Collections.Array();
        if (!Services.TryGet(out Bulwark.Sim.Pings.PingSim? sim)) return rows;
        foreach (var p in sim.Pings)
            rows.Add(new Godot.Collections.Array { p.Id, p.Owner, (int)p.Type, p.Point, p.EnemyNetId != 0, p.Killed, p.Age, p.Life });
        return rows;
    }

    /// <summary>Recent placements (newest last, within <paramref name="seconds"/>) as [owner, type, point, age] rows.</summary>
    public Godot.Collections.Array GetPingFeed(float seconds)
    {
        var rows = new Godot.Collections.Array();
        ulong now = Time.GetTicksMsec();
        _pingFeed.RemoveAll(e => now - e.TimeMs > 30_000);
        foreach (var e in _pingFeed)
        {
            float age = (now - e.TimeMs) / 1000f;
            if (age <= seconds) rows.Add(new Godot.Collections.Array { e.Owner, (int)e.Type, e.Point, age });
        }
        return rows;
    }

    public MechController? GetLocalMech() =>
        Services.TryGet<MechRegistry>(out var mechs) && mechs.TryGet(PeerIds.Host, out var mech) ? mech as MechController : null;

    public long GetSimTick() => Clock.Tick;

    public float GetSimAlpha() => Clock.Alpha;

    /// <summary>Changes whenever debug stats are added or removed.</summary>
    public int GetDebugStatsVersion() => Debug.Version;

    /// <summary>Refreshes provider stats and returns rows of <c>[category, name, formattedValue]</c>. Debug-rate only.</summary>
    public Godot.Collections.Array GetDebugRows()
    {
        Debug.Refresh();
        var rows = new Godot.Collections.Array();
        foreach (var stat in Debug.Stats)
            rows.Add(new Godot.Collections.Array { stat.Category, stat.Name, stat.FormattedValue });
        return rows;
    }

    /// <summary>Lets GDScript systems (UI, VFX glue) publish a value to the overlay.</summary>
    public void SetDebugValue(string category, string name, double value) =>
        Debug.GetOrAdd(category, name, "0.###").Value = value;
}
