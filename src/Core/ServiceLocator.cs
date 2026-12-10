namespace Bulwark.Core;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

/// <summary>
/// Registry of game-wide services (clock, event bus, transport, …), keyed by type.
/// Nodes and glue code resolve services here; sim classes should receive their
/// dependencies through constructors instead, so they stay testable without a registry.
/// </summary>
public sealed class ServiceLocator
{
    private readonly Dictionary<Type, object> _services = new();

    public void Register<T>(T service) where T : class
    {
        ArgumentNullException.ThrowIfNull(service);
        if (!_services.TryAdd(typeof(T), service))
            throw new InvalidOperationException($"Service {typeof(T).Name} is already registered.");
    }

    public T Get<T>() where T : class =>
        _services.TryGetValue(typeof(T), out var service)
            ? (T)service
            : throw new InvalidOperationException($"Service {typeof(T).Name} is not registered.");

    public bool TryGet<T>([NotNullWhen(true)] out T? service) where T : class
    {
        if (_services.TryGetValue(typeof(T), out var s))
        {
            service = (T)s;
            return true;
        }
        service = null;
        return false;
    }

    public bool Unregister<T>() where T : class => _services.Remove(typeof(T));

    public bool Has<T>() where T : class => _services.ContainsKey(typeof(T));
}
