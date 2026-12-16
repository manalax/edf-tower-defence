namespace Bulwark.Sim.Td;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Bulwark.Sim.Swarm;
using Godot;

/// <summary>Economy tunables (pure copy of <c>EconomyRulesDef</c>, F3.2).</summary>
public readonly record struct EconomyRules
{
    public int StartingPoints { get; init; }
    public float KillPointsMultiplier { get; init; }
    /// <summary>Sell refund of total spent (GDD §6.2: 50%).</summary>
    public float SellRefundFraction { get; init; }

    /// <summary>Sell refund during the prep phase (GDD §6.2: 75%; the phase arrives with F5.1).</summary>
    public float PrepSellRefundFraction { get; init; }

    /// <summary>NPC squads alive at once per mission (GDD §7.2).</summary>
    public int MaxSquads { get; init; }

    public static EconomyRules Default => new()
    {
        StartingPoints = 500, KillPointsMultiplier = 1f, SellRefundFraction = 0.5f, PrepSellRefundFraction = 0.75f, MaxSquads = 6,
    };
}

public enum PointsReason : byte
{
    Kill = 0,
    Start = 1,
    Spend = 2,
    Refund = 3,
    Bonus = 4,
    Debug = 5,
}

/// <summary>The team pool changed by <paramref name="Delta"/> (F3.2). <paramref name="SourceId"/> = who earned or spent it.</summary>
public readonly record struct PointsChanged(int Balance, int Delta, PointsReason Reason, int SourceId, Vector3 Position);

/// <summary>
/// The shared team-point pool (F3.2, GDD §6.3). Every kill, whoever made it, adds its enemy's
/// <c>KillPoints × KillPointsMultiplier</c> automatically; spending (F3.3/F3.4) goes through <see cref="TrySpend"/>,
/// which never overdraws. Also tracks points earned per source (peer id, FOB turret −2, later emplacements and
/// squads) for the debrief. Host-only; mutated from sim events and validated commands.
/// </summary>
public sealed class TeamPoints
{
    private readonly EventBus? _events;
    private readonly EnemyTypeTable _types;
    private readonly Dictionary<int, long> _earnedBy = new();

    public TeamPoints(EventBus? events, EnemyTypeTable types, EconomyRules rules)
    {
        _events = events;
        _types = types ?? throw new ArgumentNullException(nameof(types));
        Rules = rules;
        events?.Subscribe<EnemyKilled>(OnKilled);
        Reset(rules.StartingPoints);
    }

    public EconomyRules Rules { get; }

    public int Balance { get; private set; }

    public long TotalEarned { get; private set; }

    public long TotalSpent { get; private set; }

    /// <summary>Points earned from kills only (not starting points, bonuses or debug awards): the debrief payout (F5.1).</summary>
    public long KillPointsEarned { get; private set; }

    public long EarnedBy(int sourceId) => _earnedBy.TryGetValue(sourceId, out long n) ? n : 0;

    private readonly Dictionary<int, int> _sourceOwner = new();
    private readonly Dictionary<int, long> _earnedViaOwned = new();

    /// <summary>Points earned by sources a peer owns (their emplacements, F3.4), for the debrief.</summary>
    public long EarnedViaOwned(int peer) => _earnedViaOwned.TryGetValue(peer, out long n) ? n : 0;

    /// <summary>Earned by every emplacement together (source ids ≤ −1000).</summary>
    public long EarnedByEmplacements { get; private set; }

    /// <summary>Marks <paramref name="sourceId"/> (an emplacement) as owned by <paramref name="peer"/>.</summary>
    public void SetSourceOwner(int sourceId, int peer) => _sourceOwner[sourceId] = peer;

    /// <summary>Points the enemy type is worth after the multiplier.</summary>
    public int KillValue(byte typeId) =>
        (int)MathF.Round(_types[typeId].KillPoints * Rules.KillPointsMultiplier, MidpointRounding.AwayFromZero);

    /// <summary>A fresh mission: the pool is the starting points and per-source totals clear.</summary>
    public void Reset(int startingPoints)
    {
        _earnedBy.Clear();
        _earnedViaOwned.Clear();
        _sourceOwner.Clear();
        EarnedByEmplacements = 0;
        TotalEarned = 0;
        TotalSpent = 0;
        KillPointsEarned = 0;
        int delta = startingPoints - Balance;
        Balance = Math.Max(0, startingPoints);
        _events?.Publish(new PointsChanged(Balance, delta, PointsReason.Start, 0, Vector3.Zero));
    }

    public bool CanAfford(int cost) => cost >= 0 && cost <= Balance;

    /// <summary>Spends <paramref name="cost"/> if the pool holds it; otherwise changes nothing.</summary>
    public bool TrySpend(int cost, int sourceId = 0, PointsReason reason = PointsReason.Spend)
    {
        if (!CanAfford(cost)) return false;
        if (cost == 0) return true;
        Balance -= cost;
        TotalSpent += cost;
        _events?.Publish(new PointsChanged(Balance, -cost, reason, sourceId, Vector3.Zero));
        return true;
    }

    /// <summary>Returns points (e.g. selling, F3.4). Not counted as earned.</summary>
    public void Refund(int amount, int sourceId = 0)
    {
        if (amount <= 0) return;
        Balance += amount;
        _events?.Publish(new PointsChanged(Balance, amount, PointsReason.Refund, sourceId, Vector3.Zero));
    }

    /// <summary>Adds earned points (kills, bonus objectives, debug).</summary>
    public void Award(int amount, PointsReason reason, int sourceId, Vector3 position = default)
    {
        if (amount <= 0) return;
        Balance += amount;
        TotalEarned += amount;
        if (reason == PointsReason.Kill) KillPointsEarned += amount;
        _earnedBy[sourceId] = EarnedBy(sourceId) + amount;
        if (sourceId <= -1000) EarnedByEmplacements += amount;
        if (_sourceOwner.TryGetValue(sourceId, out int owner)) _earnedViaOwned[owner] = EarnedViaOwned(owner) + amount;
        _events?.Publish(new PointsChanged(Balance, amount, reason, sourceId, position));
    }

    private void OnKilled(in EnemyKilled e) => Award(KillValue(e.TypeId), PointsReason.Kill, e.KillerId, e.Position);
}

/// <summary>Debug-only: +1,000 team points (F3.2, key F12). The host rejects it in release builds.</summary>
public struct DebugPointsCommand : ICommand
{
    public int Amount;

    public readonly void Serialize(NetWriter writer) => writer.WriteInt(Amount);

    public void Deserialize(ref NetReader reader) => Amount = reader.ReadInt();
}

public static class PointsCommands
{
    public const int MaxDebugAward = 100_000;

    public static void Register(CommandDispatcher dispatcher, TeamPoints points, bool debugBuild)
    {
        dispatcher.AddValidator((in CommandContext _, in DebugPointsCommand cmd) =>
        {
            if (!debugBuild) return CommandResult.Reject(RejectReason.NotPermitted);
            return cmd.Amount is > 0 and <= MaxDebugAward ? CommandResult.Ok : CommandResult.Reject(RejectReason.InvalidArgument);
        });
        dispatcher.SetHandler((in CommandContext ctx, in DebugPointsCommand cmd) =>
            points.Award(cmd.Amount, PointsReason.Debug, ctx.SenderPeer));
    }
}

/// <summary>
/// Recent own-kill point gains per peer (F3.2 HUD popups): a small ring of {position, amount, time}. Presentation
/// feed like <c>DamageFeed</c>; no game logic.
/// </summary>
public sealed class PointsFeed
{
    public const int Capacity = 64;

    private readonly int[] _peer = new int[Capacity];
    private readonly Vector3[] _pos = new Vector3[Capacity];
    private readonly int[] _amount = new int[Capacity];
    private readonly long[] _time = new long[Capacity];
    private int _next;

    public PointsFeed(EventBus events) => events.Subscribe<PointsChanged>(OnChanged);

    /// <summary>Stopwatch timestamp of the last balance change (any reason).</summary>
    public long LastChange { get; private set; }

    private void OnChanged(in PointsChanged e)
    {
        LastChange = System.Diagnostics.Stopwatch.GetTimestamp();
        if (e.Reason != PointsReason.Kill || e.SourceId <= 0) return;
        _peer[_next] = e.SourceId;
        _pos[_next] = e.Position;
        _amount[_next] = e.Delta;
        _time[_next] = LastChange;
        _next = (_next + 1) % Capacity;
    }

    /// <summary>Gains by <paramref name="peerId"/> no older than <paramref name="maxAgeMs"/>, newest first.</summary>
    public int Recent(int peerId, double maxAgeMs, Span<(Vector3 Position, int Amount, double AgeMs)> results)
    {
        int n = 0;
        for (int k = 1; k <= Capacity && n < results.Length; k++)
        {
            int i = (_next - k + Capacity) % Capacity;
            if (_amount[i] <= 0) continue;
            double age = System.Diagnostics.Stopwatch.GetElapsedTime(_time[i]).TotalMilliseconds;
            if (age > maxAgeMs) break;
            if (_peer[i] != peerId) continue;
            results[n++] = (_pos[i], _amount[i], age);
        }
        return n;
    }
}
