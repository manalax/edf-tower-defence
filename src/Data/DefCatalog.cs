namespace Bulwark.Data;

using System;
using System.Collections.Generic;
using Bulwark.Mech;
using Godot;

/// <summary>
/// All content defs, indexed by stable string ID (ARCHITECTURE §9). Loaded once at startup from the
/// <c>/data/</c> folders and registered as a service by <c>Bootstrap</c>. Invalid or duplicate defs are
/// reported in <see cref="Errors"/> (and pushed to the Godot log) and left out.
/// </summary>
public sealed class DefCatalog
{
    public const string MechRulesId = "rules.mech";
    public const string CombatRulesId = "rules.combat";
    public const string EconomyRulesId = "rules.economy";
    public const string PingRulesId = "rules.pings";
    public const string BuildRulesId = "rules.build";

    public static readonly string[] DefaultFolders =
    {
        "res://data/parts",
        "res://data/weapons",
        "res://data/rules",
        "res://data/enemies",
        "res://data/emplacements",
        "res://data/squads",
        "res://data/missions",
    };

    private readonly Dictionary<string, DefBase> _byId = new();
    private readonly List<string> _errors = new();

    public IReadOnlyList<string> Errors => _errors;

    public int Count => _byId.Count;

    /// <summary>Loads every <c>.tres</c>/<c>.res</c> def in the folders (non-recursive).</summary>
    public static DefCatalog LoadFromFolders(IEnumerable<string> folders)
    {
        var catalog = new DefCatalog();
        foreach (var folder in folders)
        {
            if (!DirAccess.DirExistsAbsolute(folder))
            {
                catalog.Error($"Def folder '{folder}' does not exist.");
                continue;
            }
            foreach (var file in DirAccess.GetFilesAt(folder))
            {
                // Exported builds list "x.tres.remap"; load the original path.
                var name = file.EndsWith(".remap", StringComparison.Ordinal) ? file[..^".remap".Length] : file;
                if (!name.EndsWith(".tres", StringComparison.Ordinal) && !name.EndsWith(".res", StringComparison.Ordinal)) continue;
                var path = folder.TrimEnd('/') + "/" + name;
                if (ResourceLoader.Load(path) is DefBase def) catalog.Add(def, path);
                else catalog.Error($"'{path}' is not a def resource.");
            }
        }
        return catalog;
    }

    /// <summary>Adds a def after validating it. Returns false (and records an error) if it's invalid or a duplicate.</summary>
    public bool Add(DefBase def, string source = "")
    {
        ArgumentNullException.ThrowIfNull(def);
        var problems = def.Validate();
        if (problems.Count > 0)
        {
            Error($"Def '{def.Id}' ({source}) is invalid: {string.Join(" ", problems)}");
            return false;
        }
        if (!_byId.TryAdd(def.Id, def))
        {
            Error($"Duplicate def ID '{def.Id}' ({source}).");
            return false;
        }
        return true;
    }

    public bool TryGet<T>(string id, out T def) where T : DefBase
    {
        if (_byId.TryGetValue(id, out var d) && d is T typed)
        {
            def = typed;
            return true;
        }
        def = null!;
        return false;
    }

    public T Get<T>(string id) where T : DefBase =>
        TryGet<T>(id, out var def)
            ? def
            : throw new KeyNotFoundException($"No {typeof(T).Name} with ID '{id}'.");

    public IEnumerable<T> All<T>() where T : DefBase
    {
        foreach (var d in _byId.Values)
            if (d is T typed) yield return typed;
    }

    public MechRules Rules => Get<MechRulesDef>(MechRulesId).ToRules();

    /// <summary>Combat rules (F2.5), or the defaults if the content has none.</summary>
    public Bulwark.Sim.Combat.CombatRules CombatRules =>
        TryGet<CombatRulesDef>(CombatRulesId, out var def) ? def.ToRules() : Bulwark.Sim.Combat.CombatRules.Default;

    /// <summary>Ping rules (F4.7), or the defaults if the content has none.</summary>
    public Bulwark.Sim.Pings.PingRules PingRules =>
        TryGet<PingRulesDef>(PingRulesId, out var def) ? def.ToRules() : Bulwark.Sim.Pings.PingRules.Default;

    /// <summary>Economy rules (F3.2), or the defaults if the content has none.</summary>
    public Bulwark.Sim.Td.EconomyRules EconomyRules =>
        TryGet<EconomyRulesDef>(EconomyRulesId, out var def) ? def.ToRules() : Bulwark.Sim.Td.EconomyRules.Default;

    /// <summary>Build rules (F3.3), or the defaults if the content has none.</summary>
    public Bulwark.Sim.Td.BuildRules BuildRules =>
        TryGet<BuildRulesDef>(BuildRulesId, out var def) ? def.ToRules() : Bulwark.Sim.Td.BuildRules.Default;

    /// <summary>All buildables (F3.3), indexed by sorted id.</summary>
    public Bulwark.Sim.Td.EmplacementTable BuildEmplacementTable()
    {
        var list = new List<Bulwark.Sim.Td.EmplacementStats>();
        foreach (var def in All<EmplacementDef>()) list.Add(def.ToStats());
        return new Bulwark.Sim.Td.EmplacementTable(list);
    }

    /// <summary>All squad types (F4.5), indexed by sorted id.</summary>
    public Bulwark.Sim.Squads.SquadTable BuildSquadTable()
    {
        var list = new List<Bulwark.Sim.Squads.SquadStats>();
        foreach (var def in All<SquadDef>()) list.Add(def.ToStats());
        return new Bulwark.Sim.Squads.SquadTable(list);
    }

    /// <summary>Builds a mech from part IDs. Throws <see cref="KeyNotFoundException"/> for unknown IDs.</summary>
    public MechAssembly Assemble(MechLoadout loadout)
    {
        ArgumentNullException.ThrowIfNull(loadout);
        return MechAssembly.Build(
            Rules,
            Get<LegsDef>(loadout.LegsId).ToStats(),
            Get<BodyDef>(loadout.BodyId).ToStats(),
            Weapon(loadout.RightArmId),
            Weapon(loadout.LeftArmId),
            Weapon(loadout.ShoulderId));
    }

    /// <summary>All enemy types as a compact table for the swarm sim.</summary>
    public Bulwark.Sim.Swarm.EnemyTypeTable BuildEnemyTypeTable()
    {
        var stats = new List<Bulwark.Sim.Swarm.EnemyStats>();
        foreach (var def in All<EnemyDef>()) stats.Add(def.ToStats());
        return new Bulwark.Sim.Swarm.EnemyTypeTable(stats);
    }

    private WeaponStats? Weapon(string? id) =>
        string.IsNullOrEmpty(id) ? null : Get<WeaponDef>(id).ToStats();

    private void Error(string message)
    {
        _errors.Add(message);
        GD.PushError("DefCatalog: " + message);
    }
}
