namespace Bulwark.Sim.Mission;

using System;
using Bulwark.Core;
using Bulwark.Mech;

public enum MissionState : byte
{
    Running = 0,

    /// <summary>Every player is Downed; the fail fires when the beat runs out unless someone stands up.</summary>
    FailPending = 1,
    Failed = 2,
}

/// <summary>The mission is lost (F2.9; F5.1's state machine will own the outcome flow).</summary>
public readonly record struct MissionFailed(string Cause, long Tick, double SecondsSurvived);

/// <summary>
/// GDD §3.7: if every player mech is Downed at the same time, the mission fails (solo: going Downed fails it).
/// Waits <see cref="FailDelay"/> seconds first so the player sees what happened; a revive (or debug repair) in
/// that beat cancels. Pure C#: reads <see cref="IDownable"/> mechs from the <see cref="MechRegistry"/>.
/// </summary>
public sealed class MissionFailWatcher : ISimTickable
{
    /// <summary>After every other system: judges the tick's final state.</summary>
    public const int TickOrder = 900;

    public const string AllDownedCause = "All pilots downed";

    private readonly MechRegistry _mechs;
    private readonly EventBus? _events;

    public MissionFailWatcher(MechRegistry mechs, EventBus? events)
    {
        _mechs = mechs ?? throw new ArgumentNullException(nameof(mechs));
        _events = events;
    }

    public float FailDelay { get; set; } = 3f;

    public MissionState State { get; private set; }

    public float CountdownLeft { get; private set; }

    /// <summary>Sim seconds since the mission (re)started, frozen at the fail.</summary>
    public double SecondsSurvived { get; private set; }

    public string Cause { get; private set; } = "";

    public void SimTick(long tick, float dt)
    {
        if (State == MissionState.Failed) return;
        SecondsSurvived += dt;
        bool any = false, all = true;
        foreach (var mech in _mechs.All)
        {
            if (mech is not IDownable d) continue;
            any = true;
            if (!d.IsDowned) { all = false; break; }
        }
        if (!(any && all))
        {
            State = MissionState.Running;
            CountdownLeft = 0f;
            return;
        }
        if (State == MissionState.Running)
        {
            State = MissionState.FailPending;
            CountdownLeft = FailDelay;
        }
        CountdownLeft -= dt;
        if (CountdownLeft > 0f) return;
        CountdownLeft = 0f;
        State = MissionState.Failed;
        Cause = AllDownedCause;
        _events?.Publish(new MissionFailed(Cause, tick, SecondsSurvived));
    }

    /// <summary>Back to a fresh, running mission (restart).</summary>
    public void Reset()
    {
        State = MissionState.Running;
        CountdownLeft = 0f;
        SecondsSurvived = 0;
        Cause = "";
    }
}
