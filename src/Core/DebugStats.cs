namespace Bulwark.Core;

using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>One named value shown on the debug overlay.</summary>
public sealed class DebugStat
{
    internal DebugStat(string category, string name, string format, Func<double>? provider)
    {
        Category = category;
        Name = name;
        Format = format;
        Provider = provider;
    }

    public string Category { get; }

    public string Name { get; }

    /// <summary>.NET numeric format string, e.g. "0", "0.00", "N0".</summary>
    public string Format { get; }

    /// <summary>Current value. Push-style stats set this directly; provider stats are refreshed by <see cref="DebugStats.Refresh"/>.</summary>
    public double Value { get; set; }

    internal Func<double>? Provider { get; }

    public bool IsProvider => Provider is not null;

    /// <summary>Formatted with the invariant culture. Allocates: call at overlay refresh rate, not per tick.</summary>
    public string FormattedValue => Value.ToString(Format, CultureInfo.InvariantCulture);
}

/// <summary>
/// Registry of counters and timings that systems expose to the debug overlay (F0.5).
/// Two styles:
/// <list type="bullet">
/// <item><b>Push</b>: <see cref="Add"/> returns a <see cref="DebugStat"/>; the system writes <c>stat.Value</c>
/// whenever it likes (a field write, no allocation, fine per tick).</item>
/// <item><b>Pull</b>: <see cref="AddProvider"/> registers a function the overlay calls at its refresh rate.</item>
/// </list>
/// Stats are kept grouped by category, categories in first-registration order. Pure C#, main thread only.
/// The overlay itself is presentation (GDScript) and reads this through <see cref="Bootstrap"/>.
/// </summary>
public sealed class DebugStats
{
    private readonly List<DebugStat> _stats = new();

    /// <summary>Increments whenever stats are added or removed, so UIs know to rebuild their layout.</summary>
    public int Version { get; private set; }

    public IReadOnlyList<DebugStat> Stats => _stats;

    public DebugStat Add(string category, string name, string format = "0") => Insert(category, name, format, null);

    public DebugStat AddProvider(string category, string name, Func<double> provider, string format = "0")
    {
        ArgumentNullException.ThrowIfNull(provider);
        return Insert(category, name, format, provider);
    }

    /// <summary>Returns the existing push-style stat or creates one (used by GDScript glue).</summary>
    public DebugStat GetOrAdd(string category, string name, string format = "0") =>
        Find(category, name) ?? Add(category, name, format);

    public DebugStat? Find(string category, string name)
    {
        foreach (var s in _stats)
            if (s.Category == category && s.Name == name)
                return s;
        return null;
    }

    public bool Remove(DebugStat stat)
    {
        if (!_stats.Remove(stat)) return false;
        Version++;
        return true;
    }

    /// <summary>Removes every stat in <paramref name="category"/> (e.g. when a system shuts down).</summary>
    public int RemoveCategory(string category)
    {
        int removed = _stats.RemoveAll(s => s.Category == category);
        if (removed > 0) Version++;
        return removed;
    }

    /// <summary>Pulls the current value from every provider stat.</summary>
    public void Refresh()
    {
        for (int i = 0; i < _stats.Count; i++)
        {
            var s = _stats[i];
            if (s.Provider is not null) s.Value = s.Provider();
        }
    }

    private DebugStat Insert(string category, string name, string format, Func<double>? provider)
    {
        if (string.IsNullOrWhiteSpace(category)) throw new ArgumentException("Category is required.", nameof(category));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name is required.", nameof(name));
        ArgumentNullException.ThrowIfNull(format);
        if (Find(category, name) is not null)
            throw new InvalidOperationException($"Debug stat '{category}/{name}' is already registered.");
        _ = 0d.ToString(format, CultureInfo.InvariantCulture); // fail fast on a bad format string

        var stat = new DebugStat(category, name, format, provider);
        int insertAt = _stats.FindLastIndex(s => s.Category == category);
        if (insertAt < 0) _stats.Add(stat);
        else _stats.Insert(insertAt + 1, stat);
        Version++;
        return stat;
    }
}
