namespace Bulwark.Data;

using System.Collections.Generic;
using Godot;

/// <summary>Common base for content definitions referenced by stable string ID (ARCHITECTURE §9).</summary>
public abstract partial class DefBase : Resource
{
    /// <summary>Stable ID used in saves and network messages, e.g. <c>"weapon.assault_rifle"</c>. Never rename.</summary>
    [Export] public string Id { get; set; } = "";

    [Export] public string DisplayName { get; set; } = "";

    /// <summary>The ID prefix this def type requires (e.g. "legs.").</summary>
    public abstract string IdPrefix { get; }

    /// <summary>Content problems (empty when valid).</summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Id)) problems.Add("Id is empty.");
        else if (!Id.StartsWith(IdPrefix)) problems.Add($"Id '{Id}' must start with '{IdPrefix}'.");
        if (string.IsNullOrWhiteSpace(DisplayName)) problems.Add("DisplayName is empty.");
        ValidateFields(problems);
        return problems;
    }

    protected abstract void ValidateFields(List<string> problems);

    protected static void Positive(List<string> problems, string name, float value)
    {
        if (!(value > 0f)) problems.Add($"{name} must be > 0 (is {value}).");
    }

    protected static void NonNegative(List<string> problems, string name, float value)
    {
        if (!(value >= 0f)) problems.Add($"{name} must be >= 0 (is {value}).");
    }
}
