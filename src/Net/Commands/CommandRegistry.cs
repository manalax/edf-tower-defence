namespace Bulwark.Net.Commands;

using System;
using System.Collections.Generic;

/// <summary>
/// Maps command struct types to stable wire ids. Host and clients must build identical registries,
/// so ids are assigned explicitly (never by registration order). Id 0 is reserved as invalid.
/// </summary>
public sealed class CommandRegistry
{
    private readonly Dictionary<Type, ushort> _idByType = new();
    private readonly Dictionary<ushort, Type> _typeById = new();

    public void Register<T>(ushort id) where T : struct, ICommand
    {
        if (id == 0) throw new ArgumentOutOfRangeException(nameof(id), "Command id 0 is reserved.");
        if (_typeById.TryGetValue(id, out var existing))
            throw new InvalidOperationException($"Command id {id} is already used by {existing.Name}.");
        if (!_idByType.TryAdd(typeof(T), id))
            throw new InvalidOperationException($"Command {typeof(T).Name} is already registered.");
        _typeById.Add(id, typeof(T));
    }

    public ushort IdOf<T>() where T : struct, ICommand =>
        _idByType.TryGetValue(typeof(T), out var id)
            ? id
            : throw new InvalidOperationException($"Command {typeof(T).Name} is not registered.");

    public bool IsRegistered(ushort id) => _typeById.ContainsKey(id);

    public int Count => _idByType.Count;
}
