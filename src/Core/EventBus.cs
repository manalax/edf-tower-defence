namespace Bulwark.Core;

using System;
using System.Threading;

/// <summary>Handler for an event of type <typeparamref name="T"/>. Events are passed by readonly reference.</summary>
public delegate void EventCallback<T>(in T evt) where T : struct;

/// <summary>
/// Typed, synchronous event bus (ARCHITECTURE §3 rule 4). The sim publishes struct events
/// (<c>EnemyKilled</c>, <c>WaveStarted</c>, …); presentation and replication subscribe.
/// <para>
/// Publishing does not allocate: each event type gets a dense integer id, handlers live in
/// copy-on-write arrays, and events are structs passed by <c>in</c> reference.
/// Subscribing/unsubscribing allocates and is meant for setup time, not per tick.
/// Changes made during a dispatch take effect from the next <see cref="Publish{T}"/>.
/// Handler exceptions propagate to the publisher (fail fast).
/// </para>
/// Not thread-safe: publish and subscribe from the main/sim thread only.
/// </summary>
public sealed class EventBus
{
    private static int s_nextTypeId = -1;

    private object?[] _channels = new object?[16];

    public void Subscribe<T>(EventCallback<T> handler) where T : struct
    {
        ArgumentNullException.ThrowIfNull(handler);
        GetOrCreateChannel<T>().Add(handler);
    }

    /// <returns>True if the handler was subscribed.</returns>
    public bool Unsubscribe<T>(EventCallback<T> handler) where T : struct
    {
        ArgumentNullException.ThrowIfNull(handler);
        return TryGetChannel<T>() is { } channel && channel.Remove(handler);
    }

    /// <summary>Dispatches <paramref name="evt"/> to every current subscriber, in subscription order.</summary>
    public void Publish<T>(in T evt) where T : struct
    {
        var channel = TryGetChannel<T>();
        if (channel is null) return;
        var handlers = channel.Handlers;
        for (int i = 0; i < handlers.Length; i++)
            handlers[i](in evt);
    }

    public int SubscriberCount<T>() where T : struct => TryGetChannel<T>()?.Handlers.Length ?? 0;

    private Channel<T>? TryGetChannel<T>() where T : struct
    {
        int id = TypeId<T>.Value;
        return id < _channels.Length ? (Channel<T>?)_channels[id] : null;
    }

    private Channel<T> GetOrCreateChannel<T>() where T : struct
    {
        int id = TypeId<T>.Value;
        if (id >= _channels.Length)
            Array.Resize(ref _channels, Math.Max(id + 1, _channels.Length * 2));
        return (Channel<T>)(_channels[id] ??= new Channel<T>());
    }

    private static class TypeId<T>
    {
        public static readonly int Value = Interlocked.Increment(ref s_nextTypeId);
    }

    private sealed class Channel<T> where T : struct
    {
        public EventCallback<T>[] Handlers = Array.Empty<EventCallback<T>>();

        public void Add(EventCallback<T> handler)
        {
            var next = new EventCallback<T>[Handlers.Length + 1];
            Handlers.CopyTo(next, 0);
            next[^1] = handler;
            Handlers = next;
        }

        public bool Remove(EventCallback<T> handler)
        {
            int index = Array.IndexOf(Handlers, handler);
            if (index < 0) return false;
            var next = new EventCallback<T>[Handlers.Length - 1];
            Array.Copy(Handlers, 0, next, 0, index);
            Array.Copy(Handlers, index + 1, next, index, next.Length - index);
            Handlers = next;
            return true;
        }
    }
}
