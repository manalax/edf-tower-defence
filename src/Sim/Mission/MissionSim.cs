namespace Bulwark.Sim.Mission;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using Bulwark.Net.Commands;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.Td;

/// <summary>Mission phases (F5.1, GDD §10.1). The debrief is the UI over Victory/Defeat.</summary>
public enum MissionPhase : byte
{
    /// <summary>No mission loaded (free sandbox).</summary>
    None = 0,
    Briefing = 1,
    Prep = 2,
    Wave = 3,
    Intermission = 4,
    Victory = 5,
    Defeat = 6,
}

public sealed class WaveStats
{
    public string Label = "";
    public float MaxDuration = 240f;
    public bool Boss;
    public SpawnGroupStats[] Groups = Array.Empty<SpawnGroupStats>();
}

/// <summary>One spawn group of a wave (F5.2): <see cref="Count"/> enemies of <see cref="EnemyId"/> from
/// <see cref="SpawnPoint"/>, spread evenly from <see cref="StartTime"/> over <see cref="Duration"/> seconds.</summary>
public sealed class SpawnGroupStats
{
    /// <summary>"" = the map's first spawn point; "*" = round-robin over all of them.</summary>
    public const string AnyPoint = "*";

    public string EnemyId = "";
    public int Count = 1;
    public string SpawnPoint = "";
    public float StartTime;
    public float Duration;
}

public sealed class MissionStats
{
    public string Id = "";
    public string DisplayName = "";
    public string Description = "";
    public WaveStats[] Waves = Array.Empty<WaveStats>();
    public float PrepSeconds = 60f;
    public float IntermissionSeconds = 20f;
    public float BriefingAutoDeploySeconds = 15f;
    public int StartingPoints = -1;
    public string[] EnemyIds = Array.Empty<string>();
    public int BasePayout = 1000;
    public int PerWavePayout = 300;
    public float CreditsPerKillPoint = 1f;
    public float FobBonusFraction = 0.5f;
    public float DefeatFraction = 0.5f;
    public ObjectiveStats[] Objectives = Array.Empty<ObjectiveStats>();

    /// <summary>F5.6: false locks the gameplay-changing debug commands (ids 900–999) for this mission.</summary>
    public bool AllowDebugCommands = true;

    /// <summary>
    /// Cross-reference check (F5.2): every group's enemy id must exist and every named spawn point must be on the map.
    /// </summary>
    public List<string> CheckRefs(Func<string, bool> enemyExists, string[] spawnPointIds,
        Func<string, bool>? markerExists = null, Func<string, bool>? squadExists = null)
    {
        var p = new List<string>();
        foreach (var o in Objectives)
        {
            string at = $"Objective '{o.DisplayName}'";
            if (o.NeedsMarker && markerExists is not null && !markerExists(o.MarkerId)) p.Add($"{at}: unknown map marker '{o.MarkerId}'.");
            if (o.Kind == ObjectiveKind.Hive)
            {
                if (Array.IndexOf(spawnPointIds, o.SpawnPointId) < 0) p.Add($"{at}: unknown spawn point '{o.SpawnPointId}'.");
                if (!enemyExists(o.GuardEnemyId)) p.Add($"{at}: unknown guard enemy '{o.GuardEnemyId}'.");
            }
            if (o.Kind == ObjectiveKind.Rescue && squadExists is not null && !squadExists(o.SquadId)) p.Add($"{at}: unknown squad '{o.SquadId}'.");
        }
        for (int w = 0; w < Waves.Length; w++)
            foreach (var g in Waves[w].Groups)
            {
                if (!enemyExists(g.EnemyId)) p.Add($"Wave {w + 1}: unknown enemy '{g.EnemyId}'.");
                if (g.SpawnPoint.Length > 0 && g.SpawnPoint != SpawnGroupStats.AnyPoint && Array.IndexOf(spawnPointIds, g.SpawnPoint) < 0)
                    p.Add($"Wave {w + 1}: unknown spawn point '{g.SpawnPoint}'.");
                if (spawnPointIds.Length == 0) p.Add($"Wave {w + 1}: the map has no spawn points.");
            }
        return p;
    }
}

public readonly record struct MissionPhaseChanged(MissionPhase Phase, MissionPhase Previous, int Wave);

/// <summary>Wave <paramref name="Index"/> (0-based) of <paramref name="Count"/> started.</summary>
public readonly record struct WaveStarted(int Index, int Count);

/// <summary>Wave ended: cleared, or forced by its MaxDuration (or a debug skip) with survivors alive.</summary>
public readonly record struct WaveCleared(int Index, bool Forced);

public readonly record struct MissionVictory(long Tick, double Seconds);

/// <summary>One line of the debrief payout.</summary>
public readonly record struct PayoutLine(string Label, int Credits);

public static class MissionPayout
{
    /// <summary>
    /// GDD §10.1 debrief. Victory = base + per-wave × waves cleared + credits per kill point × kill points earned
    /// + FOB bonus (fraction × base × FOB HP fraction). Defeat = defeat fraction × (per-wave + kill parts).
    /// </summary>
    public static List<PayoutLine> Compute(MissionStats m, bool victory, int wavesCleared, long killPointsEarned, float fobHpFraction,
        IReadOnlyList<ObjectiveState>? objectives = null)
    {
        var lines = new List<PayoutLine>(4);
        int waves = m.PerWavePayout * Math.Max(0, wavesCleared);
        int kills = (int)Math.Round(m.CreditsPerKillPoint * Math.Max(0, killPointsEarned));
        if (victory)
        {
            lines.Add(new PayoutLine("Mission complete", m.BasePayout));
            lines.Add(new PayoutLine($"Waves cleared ×{wavesCleared}", waves));
            lines.Add(new PayoutLine("Kills", kills));
            lines.Add(new PayoutLine($"FOB intact {(int)MathF.Round(Math.Clamp(fobHpFraction, 0f, 1f) * 100f)}%",
                (int)MathF.Round(m.FobBonusFraction * m.BasePayout * Math.Clamp(fobHpFraction, 0f, 1f))));
            // F5.3: completed bonus objectives pay their credits on victory only.
            if (objectives is not null)
                foreach (var o in objectives)
                    if (o.Status == ObjectiveStatus.Complete && o.Stats.RewardCredits > 0)
                        lines.Add(new PayoutLine($"Bonus: {o.Stats.DisplayName}", o.Stats.RewardCredits));
        }
        else
        {
            lines.Add(new PayoutLine($"Waves cleared ×{wavesCleared} (defeat {(int)MathF.Round(m.DefeatFraction * 100f)}%)", (int)MathF.Round(waves * m.DefeatFraction)));
            lines.Add(new PayoutLine($"Kills (defeat {(int)MathF.Round(m.DefeatFraction * 100f)}%)", (int)MathF.Round(kills * m.DefeatFraction)));
        }
        return lines;
    }

    public static int Total(List<PayoutLine> lines)
    {
        int t = 0;
        foreach (var l in lines) t += l.Credits;
        return t;
    }
}

/// <summary>
/// The defence mission state machine (F5.1, GDD §10.1): Briefing → Prep → Wave ↔ Intermission → Victory/Defeat.
/// Host-side. Briefing runs with the clock paused, so <see cref="Deploy"/> is host-local mission control (like
/// restart). Prep/intermissions count down and end early on the host's Ready. A wave ends when its spawner reports
/// <see cref="SpawningDone"/> (until F5.2 it is set at wave start) and no enemies are alive for
/// <see cref="ClearGrace"/>, or after its MaxDuration. Defeat comes from <see cref="MissionFailWatcher"/>, which is
/// only armed while the mission is being played.
/// </summary>
public sealed class MissionSim : ISimTickable
{
    public const int TickOrder = 880;
    public const float ClearGrace = 3f;

    private readonly EventBus? _events;

    public EnemySim? Enemies { get; set; }
    public TeamPoints? Points { get; set; }
    public FobSim? Fob { get; set; }
    public EmplacementSim? Emplacements { get; set; }
    public MissionFailWatcher? Watcher { get; set; }

    /// <summary>Bonus objectives (F5.3): loaded on deploy, ticking while the mission is played.</summary>
    public ObjectiveSim? Objectives { get; set; }

    /// <summary>Spawns each wave's groups (F5.2). Without one, waves rely on debug spawns.</summary>
    public WaveSpawner? Spawner { get; set; }

    public MissionSim(EventBus? events)
    {
        _events = events;
        events?.Subscribe<MissionFailed>(OnFailed);
        UpdateGates();
    }

    public MissionStats? Mission { get; private set; }
    public MissionPhase Phase { get; private set; }

    /// <summary>Current wave, 0-based (−1 before the first).</summary>
    public int CurrentWave { get; private set; } = -1;
    public int WaveCount => Mission?.Waves.Length ?? 0;
    public int WavesCleared { get; private set; }
    public float PhaseTimeLeft { get; private set; }
    public float WaveElapsed { get; private set; }

    /// <summary>The wave's spawner has nothing left to spawn (F5.2). <see cref="SetSpawningDone"/> overrides it (tests).</summary>
    public bool SpawningDone => _spawningOverride ?? Spawner?.Done ?? true;

    /// <summary>Enemies alive plus still to spawn this wave (HUD).</summary>
    public int WaveRemaining => (Enemies?.WaveCount ?? 0) + (Phase == MissionPhase.Wave ? Spawner?.Remaining ?? 0 : 0);

    private bool? _spawningOverride;

    /// <summary>Sim seconds since deploy (frozen at the end).</summary>
    public double MissionSeconds { get; private set; }
    public string Cause { get; private set; } = "";
    public float FobHpFractionAtEnd { get; private set; } = 1f;

    private float _clearTimer;

    /// <summary>Debug commands are allowed: no mission loaded (sandbox), or the mission allows them (F5.6).</summary>
    public bool DebugAllowed => Mission is null || Mission.AllowDebugCommands;

    public bool IsPlaying => Phase is MissionPhase.Prep or MissionPhase.Wave or MissionPhase.Intermission;

    public void Load(MissionStats mission)
    {
        Mission = mission ?? throw new ArgumentNullException(nameof(mission));
        Restart();
    }

    /// <summary>No mission any more (the level unloaded): back to the free sandbox.</summary>
    public void Unload()
    {
        Mission = null;
        CurrentWave = -1;
        Objectives?.Reset();
        SetPhase(MissionPhase.None);
    }

    /// <summary>Back to the briefing of the loaded mission (or None without one).</summary>
    public void Reset()
    {
        if (Mission is null)
        {
            Phase = MissionPhase.None;
            UpdateGates();
            return;
        }
        Restart();
    }

    private void Restart()
    {
        CurrentWave = -1;
        WavesCleared = 0;
        PhaseTimeLeft = 0f;
        WaveElapsed = 0f;
        MissionSeconds = 0;
        Cause = "";
        FobHpFractionAtEnd = 1f;
        _spawningOverride = null;
        Objectives?.Reset();
        if (Mission!.StartingPoints >= 0) Points?.Reset(Mission.StartingPoints);
        SetPhase(MissionPhase.Briefing);
    }

    /// <summary>Briefing → Prep (host-local: the clock is paused during the briefing).</summary>
    public bool Deploy()
    {
        if (Phase != MissionPhase.Briefing) return false;
        PhaseTimeLeft = Mission!.PrepSeconds;
        Objectives?.Load(Mission.Objectives);
        SetPhase(MissionPhase.Prep);
        return true;
    }

    public RejectReason CheckReady(int sender)
    {
        if (sender != Bulwark.Net.PeerIds.Host) return RejectReason.NotPermitted;
        return Phase is MissionPhase.Prep or MissionPhase.Intermission ? RejectReason.None : RejectReason.InvalidState;
    }

    /// <summary>The host is ready: ends Prep/intermission now.</summary>
    public void Ready()
    {
        if (Phase is MissionPhase.Prep or MissionPhase.Intermission) StartWave(CurrentWave + 1);
    }

    /// <summary>Test/debug override of <see cref="SpawningDone"/> for the current wave.</summary>
    public void SetSpawningDone(bool done) => _spawningOverride = done;

    /// <summary>Debug: ends Prep/intermission, or force-ends the current wave.</summary>
    public void SkipPhase()
    {
        if (Phase is MissionPhase.Prep or MissionPhase.Intermission) StartWave(CurrentWave + 1);
        else if (Phase == MissionPhase.Wave) EndWave(true);
    }

    /// <summary>Debug: jump to Victory (counts the current wave as cleared).</summary>
    public void ForceVictory()
    {
        if (!IsPlaying) return;
        if (Phase == MissionPhase.Wave) WavesCleared = Math.Max(WavesCleared, CurrentWave + 1);
        WinMission(0);
    }

    public void SimTick(long tick, float dt)
    {
        if (!IsPlaying) return;
        MissionSeconds += dt;
        switch (Phase)
        {
            case MissionPhase.Prep:
            case MissionPhase.Intermission:
                PhaseTimeLeft -= dt;
                if (PhaseTimeLeft <= 0f) StartWave(CurrentWave + 1);
                break;
            case MissionPhase.Wave:
                WaveElapsed += dt;
                bool empty = (Enemies?.WaveCount ?? 0) == 0; // hive guards (F5.3) don't hold a wave open
                _clearTimer = SpawningDone && empty ? _clearTimer + dt : 0f;
                if (_clearTimer >= ClearGrace) EndWave(false, tick);
                else if (WaveElapsed >= Mission!.Waves[CurrentWave].MaxDuration) EndWave(true, tick);
                break;
        }
    }

    private void StartWave(int index)
    {
        CurrentWave = index;
        WaveElapsed = 0f;
        _clearTimer = 0f;
        PhaseTimeLeft = 0f;
        _spawningOverride = null;
        SetPhase(MissionPhase.Wave);
        Spawner?.Begin(Mission!.Waves[index]);
        _events?.Publish(new WaveStarted(index, WaveCount));
    }

    private void EndWave(bool forced, long tick = 0)
    {
        WavesCleared = CurrentWave + 1;
        _events?.Publish(new WaveCleared(CurrentWave, forced));
        if (CurrentWave + 1 >= WaveCount)
        {
            WinMission(tick);
            return;
        }
        PhaseTimeLeft = Mission!.IntermissionSeconds;
        SetPhase(MissionPhase.Intermission);
    }

    private void WinMission(long tick)
    {
        FobHpFractionAtEnd = FobFraction();
        Objectives?.OnVictory();
        SetPhase(MissionPhase.Victory);
        _events?.Publish(new MissionVictory(tick, MissionSeconds));
    }

    private void OnFailed(in MissionFailed e)
    {
        if (!IsPlaying) return;
        Cause = e.Cause;
        FobHpFractionAtEnd = FobFraction();
        SetPhase(MissionPhase.Defeat);
    }

    private float FobFraction() => Fob is { Active: true } f && f.Stats.MaxHp > 0f ? Math.Clamp(f.Hp / f.Stats.MaxHp, 0f, 1f) : 0f;

    public List<PayoutLine> Payout() =>
        Mission is null ? new List<PayoutLine>()
            : MissionPayout.Compute(Mission, Phase == MissionPhase.Victory, WavesCleared, Points?.KillPointsEarned ?? 0, FobHpFractionAtEnd, Objectives?.Objectives);

    private void SetPhase(MissionPhase phase)
    {
        var prev = Phase;
        Phase = phase;
        if (phase != MissionPhase.Wave) Spawner?.Stop(); // a forced end, victory, defeat or reset drops pending spawns
        UpdateGates();
        if (prev != phase) _events?.Publish(new MissionPhaseChanged(phase, prev, CurrentWave));
    }

    private void UpdateGates()
    {
        if (Emplacements is not null) Emplacements.PrepPhase = Phase == MissionPhase.Prep;
        // Sandbox (None) keeps the F2.9 fail rule; a loaded mission only fails while being played.
        if (Watcher is not null) Watcher.Enabled = Phase == MissionPhase.None || IsPlaying;
        if (Objectives is not null) Objectives.Running = IsPlaying;
    }

    /// <summary>Re-applies the gates after the service references are set.</summary>
    public void Attach() => UpdateGates();
}
