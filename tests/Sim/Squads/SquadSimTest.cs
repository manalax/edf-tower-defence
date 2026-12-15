namespace Bulwark.Tests.Sim.Squads;

using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Combat;
using Bulwark.Sim.Corpses;
using Bulwark.Sim.Flow;
using Bulwark.Sim.Projectiles;
using Bulwark.Sim.Squads;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Swarm;
using Bulwark.Tests.Sim.Td;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F4.5: buying, orders, A* movement, shooting with credit, deaths and NPC friendly fire (pure).</summary>
[TestSuite]
public class SquadSimTest
{
    private const float Dt = 1f / 30f;

    internal static readonly SquadStats Rifle = new()
    {
        Id = "squad.rifle_team", DisplayName = "Rifle Team", Cost = 350, Members = 6, MemberHp = 300f, KineticArmour = 100f,
        Speed = 6f, Radius = 0.4f, Height = 1.8f, Range = 40f, FireInterval = 0.5f, Damage = 25f, ProjectileSpeed = 320f,
        Spread = 0.02f, Impulse = 1f, HoldRadius = 15f, FormationSpacing = 2.2f,
    };

    internal sealed class Rig
    {
        public readonly GameClock Clock = new();
        public readonly EventBus Events = new();
        public readonly SimWorld World = new();
        public readonly AggroTargets Targets = new();
        public readonly EnemySim Enemies;
        public readonly CorpseSim Corpses;
        public readonly ProjectilePool Pool = new(2048);
        public readonly ProjectileSystem Projectiles;
        public readonly FlowFieldService Flow;
        public readonly TeamPoints Points;
        public readonly FobSim Fob;
        public readonly SquadSim Squads;
        public readonly CommandSender Sender;
        public readonly List<CommandRejected> Rejected = new();
        public readonly List<EnemyKilled> Kills = new();
        public readonly List<SquadLost> Lost = new();
        public readonly Vector3 Goal = new(0, 0, -45);
        public Vector3? MechAt;

        public Rig(System.Action<CostField>? statics = null, int maxSquads = 6)
        {
            var hf = BuildGridTest.Terrain();
            World.SetMap(hf, null);
            World.SetObjectives(Goal, 6f, new[] { new Vector3(0, 0, 40) });
            var types = new EnemyTypeTable(new[] { EnemySimTest.Skitter });
            Enemies = new EnemySim(types, World, Events) { Targets = Targets };
            Corpses = new CorpseSim(types, World, Events) { Enemies = Enemies };
            Enemies.Piles = Corpses;
            Projectiles = new ProjectileSystem(Pool, World, Events, collideWithStatics: false)
            {
                Combat = new CombatTargets { Enemies = Enemies, Corpses = Corpses, Aggro = Targets },
            };
            Points = new TeamPoints(Events, types, EconomyRules.Default);
            Flow = new FlowFieldService(World);
            var cost = new CostField(FlowGrid.Over(hf));
            statics?.Invoke(cost);
            Flow.SetMap(cost, Goal.X, Goal.Z, 6f);
            Flow.WaitForPending();
            Flow.SimTick(0, Dt);
            Fob = new FobSim(World, Events, FobStats.Default with { TurretRange = 0.01f }) { Targets = Targets, Enemies = Enemies, Pool = Pool };
            Fob.SimTick(0, Dt);
            Squads = new SquadSim(World, Events, new SquadTable(new[] { Rifle }), maxSquads)
            {
                Targets = Targets, Enemies = Enemies, Pool = Pool, Points = Points, Flow = Flow, Fob = Fob,
                MechPosition = peer => peer == 7 ? MechAt : null,
            };
            var transport = new LoopbackTransport();
            var registry = CommandCatalog.CreateRegistry();
            var dispatcher = new CommandDispatcher(registry, Events);
            SquadCommands.Register(dispatcher, Squads);
            Sender = new CommandSender(transport, registry);
            Clock.Register(new CommandPump(transport, dispatcher), CommandPump.TickOrder);
            Events.Subscribe((in CommandRejected e) => Rejected.Add(e));
            Events.Subscribe((in EnemyKilled e) => Kills.Add(e));
            Events.Subscribe((in SquadLost e) => Lost.Add(e));
        }

        public void Send<T>(T cmd) where T : struct, ICommand
        {
            Sender.Send(cmd);
            Clock.Advance(Clock.TickDelta);
        }

        public void Tick()
        {
            Flow.SimTick(0, Dt);
            Enemies.Step(Dt);
            Corpses.Step(Dt);
            Squads.Step(Dt);
            Projectiles.Step(Dt);
        }

        public void Ticks(int n)
        {
            for (int i = 0; i < n; i++) Tick();
        }

        public Squad Buy()
        {
            int before = Squads.Squads.Count;
            Send(new BuySquadRequest { TypeIndex = 0 });
            AssertThat(Squads.Squads.Count).IsEqual(before + 1);
            return Squads.Squads[^1];
        }

        public void Order(Squad sq, SquadOrderKind kind, Vector3 point, float radius = 15f, int target = 0)
        {
            var cmd = new SquadOrderCommand { Kind = kind, Point = point, Radius = radius, TargetId = target };
            cmd.SetIds(new[] { sq.Id });
            Send(cmd);
        }

        public Vector3 Centroid(Squad sq)
        {
            var c = Vector3.Zero;
            int n = 0;
            foreach (int m in sq.Members) if (Squads.Alive[m]) { c += Squads.Position[m]; n++; }
            return n > 0 ? c / n : c;
        }
    }

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void BuyingSpendsDeploysAtTheFobAndRespectsCapAndPoints()
    {
        var rig = new Rig(maxSquads: 2);
        var sq = rig.Buy();
        AssertThat(rig.Points.Balance).IsEqual(150);
        AssertThat(sq.Alive).IsEqual(6);
        AssertThat(sq.Owner).IsEqual(PeerIds.Host);
        foreach (int m in sq.Members) AssertThat(Flat(rig.Squads.Position[m], rig.Fob.Position)).IsBetween(8f, 22f);
        AssertThat(rig.Targets.ById(SquadSim.MemberTargetIdBase + sq.Members[0])!.Kind).IsEqual(TargetKind.Squad);
        rig.Send(new BuySquadRequest { TypeIndex = 0 });
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InsufficientPoints);
        rig.Points.Award(2000, PointsReason.Debug, 1);
        rig.Buy();
        rig.Send(new BuySquadRequest { TypeIndex = 0 });
        AssertThat(rig.Rejected[^1].Reason).IsEqual(RejectReason.InvalidState); // cap 2
        AssertThat(rig.Squads.CheckOrder(sq.Id, 2, SquadOrderKind.Move, 0)).IsEqual(RejectReason.NotOwner);
    }

    [TestCase]
    public void MovePathsAroundWallsAndArrives()
    {
        // A static band across the map at z ∈ [−22, −18) with a gap at x ∈ [20, 28).
        var rig = new Rig(cost =>
        {
            var g = cost.Grid;
            for (int j = 0; j < g.Depth; j++)
                for (int i = 0; i < g.Width; i++)
                {
                    float x = g.CenterX(i), z = g.CenterZ(j);
                    if (z >= -22f && z < -18f && !(x >= 20f && x < 28f)) cost.Static[g.Index(i, j)] = CellKind.Static;
                }
        });
        var sq = rig.Buy();
        var target = new Vector3(0, 0, 0);
        float straight = Flat(sq.Anchor, target);
        rig.Order(sq, SquadOrderKind.Move, target);
        float pathLen = 0f;
        var prev = sq.Anchor;
        foreach (var w in sq.Waypoints) { pathLen += Flat(prev, w); prev = w; }
        AssertThat(pathLen).IsGreater(straight + 10f);
        var g2 = rig.Flow.Cost!.Grid;
        for (int t = 0; t < 30 * 30 && !(sq.Arrived && Flat(rig.Centroid(sq), target) < 4f); t++)
        {
            rig.Tick();
            foreach (int m in sq.Members)
            {
                var p = rig.Squads.Position[m];
                AssertThat((int)rig.Flow.Cost!.Static[g2.IndexOf(p.X, p.Z)]).IsEqual(0);
            }
        }
        AssertThat(Flat(rig.Centroid(sq), target)).IsLess(4f);
        AssertThat(sq.Order).IsEqual(SquadOrderKind.Move);
    }

    [TestCase]
    public void FightsBackWithCreditAndNpcRounds()
    {
        var rig = new Rig();
        var sq = rig.Buy();
        var c = rig.Centroid(sq);
        for (int i = 0; i < 10; i++) rig.Enemies.Spawn(0, c + new Vector3(-9 + 2 * i, 0, 30));
        bool npcRound = false, attackedMember = false;
        for (int t = 0; t < 12 * 30; t++)
        {
            rig.Tick();
            for (int k = 0; k < rig.Pool.Count && !npcRound; k++)
                npcRound |= rig.Pool.Attacker[rig.Pool.ActiveSlot(k)] == CombatantKind.NpcAlly;
            for (int k = 0; k < rig.Enemies.Count; k++)
            {
                int tid = rig.Enemies.TargetId[rig.Enemies.ActiveSlot(k)] - SquadSim.MemberTargetIdBase;
                attackedMember |= tid >= 0 && tid < rig.Squads.Capacity;
            }
        }
        int src = SquadSim.SourceIdOf(sq.Id);
        int mine = rig.Kills.FindAll(k => k.KillerId == src).Count;
        AssertThat(npcRound).IsTrue();
        AssertThat(attackedMember).IsTrue();
        AssertThat(mine).IsGreaterEqual(5);
        AssertThat(rig.Points.EarnedViaOwned(PeerIds.Host)).IsEqual(rig.Points.EarnedBy(src));
        AssertThat(rig.Points.EarnedBy(src)).IsGreater(0L);
    }

    [TestCase]
    public void HoldFollowGuardRetreat()
    {
        var rig = new Rig();
        var sq = rig.Buy();
        // Hold Area: go there and stay within the radius.
        var hold = new Vector3(-20, 0, -20);
        rig.Order(sq, SquadOrderKind.HoldArea, hold, 10f);
        rig.Ticks(15 * 30);
        foreach (int m in sq.Members) AssertThat(Flat(rig.Squads.Position[m], hold)).IsLess(10f);

        // Follow a mech that walks away, then stops.
        rig.MechAt = new Vector3(-20, 0, -10);
        rig.Order(sq, SquadOrderKind.Follow, Vector3.Zero, 0f, 7);
        for (int t = 0; t < 10 * 30; t++)
        {
            rig.MechAt = new Vector3(-20 + t * 0.05f, 0, -10);
            rig.Tick();
        }
        rig.Ticks(6 * 30);
        AssertThat(Flat(rig.Centroid(sq), rig.MechAt!.Value)).IsLess(10f);

        // Guard the FOB: holds close to it.
        rig.Order(sq, SquadOrderKind.Guard, Vector3.Zero, 0f, FobSim.FobTargetId);
        rig.Ticks(15 * 30);
        AssertThat(Flat(sq.Anchor, rig.Fob.Position)).IsLess(SquadSim.GuardRadius + 3f);

        // Retreat from afar: ends on the FOB's rim and holds there.
        rig.Order(sq, SquadOrderKind.Move, new Vector3(20, 0, 0));
        rig.Ticks(15 * 30);
        rig.Order(sq, SquadOrderKind.Retreat, Vector3.Zero);
        rig.Ticks(20 * 30);
        AssertThat(sq.Order).IsEqual(SquadOrderKind.HoldArea);
        AssertThat(Flat(rig.Centroid(sq), rig.Fob.Position)).IsLess(20f);
    }

    [TestCase]
    public void DeadMembersAreNotReplacedAndALostSquadFreesTheCap()
    {
        var rig = new Rig(maxSquads: 1);
        var sq = rig.Buy();
        var target = rig.Squads.TargetOf(sq.Members[0]);
        target.ApplyDamage(new DamageResult(1000f, 0f), Vector3.Zero, Vector3.Forward, 0);
        AssertThat(sq.Alive).IsEqual(5);
        AssertThat(rig.Targets.ById(target.TargetId)).IsNull();
        rig.Ticks(30);
        AssertThat(sq.Alive).IsEqual(5);
        foreach (int m in sq.Members.ToArray()) rig.Squads.TargetOf(m).ApplyDamage(new DamageResult(1000f, 0f), Vector3.Zero, Vector3.Forward, 0);
        AssertThat(rig.Lost.Count).IsEqual(1);
        AssertThat(rig.Squads.Squads.Count).IsEqual(0);
        rig.Points.Award(1000, PointsReason.Debug, 1);
        rig.Buy(); // cap freed
    }

    [TestCase]
    public void NpcFireNeverHurtsPlayersAndPlayerSplashHurtsNpcsAQuarter()
    {
        var rules = CombatRules.Default;
        var npcOnPlayer = DamageResolver.Resolve(new DamageEvent
        {
            Attacker = CombatantKind.NpcAlly, Victim = CombatantKind.Player, Damage = 25f, Type = Bulwark.Mech.DamageType.Kinetic, Impulse = 1f,
        }, rules);
        AssertThat(npcOnPlayer.Damage).IsEqual(0f);
        AssertThat(npcOnPlayer.Impulse).IsEqual(1f);

        var rig = new Rig();
        var sq = rig.Buy();
        int m = sq.Members[0];
        var at = rig.Squads.Position[m];
        float hp0 = rig.Squads.Hp[m];
        // A player missile bursting right on the rifleman: 300 × 0.25 (player → NPC) × 1000 / 1100 (armour 100).
        rig.Pool.Spawn(new ProjectileSpawn
        {
            Position = at + new Vector3(0, 6, 0), Velocity = Vector3.Down * 120f, Lifetime = 2f, Damage = 300f, OwnerId = 1,
            Impulse = 8f, SplashRadius = 4f, Attacker = CombatantKind.Player,
        });
        for (int i = 0; i < 10; i++) rig.Projectiles.Step(Dt);
        AssertThat(hp0 - rig.Squads.Hp[m]).IsEqualApprox(300f * 0.25f * 1000f / 1100f, 3f);
    }
#pragma warning restore GdUnit0501
}
