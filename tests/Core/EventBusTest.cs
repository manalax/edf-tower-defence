namespace Bulwark.Tests.Core;

using System;
using System.Collections.Generic;
using Bulwark.Core;
using GdUnit4;
using static GdUnit4.Assertions;

[TestSuite]
public class EventBusTest
{
    private readonly record struct Hit(int Target, float Damage);
    private readonly record struct Killed(int Target);

    [TestCase]
    public void SubscriberReceivesPublishedEvent()
    {
        var bus = new EventBus();
        Hit received = default;
        bus.Subscribe((in Hit e) => received = e);
        bus.Publish(new Hit(7, 12.5f));
        AssertThat(received.Target).IsEqual(7);
        AssertThat(received.Damage).IsEqual(12.5f);
    }

    [TestCase]
    public void PublishWithoutSubscribersIsNoOp()
    {
        var bus = new EventBus();
        bus.Publish(new Hit(1, 1f));
        AssertThat(bus.SubscriberCount<Hit>()).IsEqual(0);
    }

    [TestCase]
    public void SubscribersRunInSubscriptionOrder()
    {
        var bus = new EventBus();
        var log = new List<string>();
        bus.Subscribe((in Hit _) => log.Add("first"));
        bus.Subscribe((in Hit _) => log.Add("second"));
        bus.Subscribe((in Hit _) => log.Add("third"));
        bus.Publish(new Hit());
        AssertThat(log).ContainsExactly("first", "second", "third");
    }

    [TestCase]
    public void EventTypesAreIsolated()
    {
        var bus = new EventBus();
        int hits = 0, kills = 0;
        bus.Subscribe((in Hit _) => hits++);
        bus.Subscribe((in Killed _) => kills++);
        bus.Publish(new Killed(3));
        bus.Publish(new Killed(4));
        bus.Publish(new Hit());
        AssertThat(hits).IsEqual(1);
        AssertThat(kills).IsEqual(2);
    }

    [TestCase]
    public void BusesAreIndependent()
    {
        var a = new EventBus();
        var b = new EventBus();
        int count = 0;
        a.Subscribe((in Hit _) => count++);
        b.Publish(new Hit());
        AssertThat(count).IsEqual(0);
    }

    [TestCase]
    public void UnsubscribeStopsDelivery()
    {
        var bus = new EventBus();
        int count = 0;
        EventCallback<Hit> handler = (in Hit _) => count++;
        bus.Subscribe(handler);
        bus.Publish(new Hit());
        AssertThat(bus.Unsubscribe(handler)).IsTrue();
        bus.Publish(new Hit());
        AssertThat(count).IsEqual(1);
        AssertThat(bus.Unsubscribe(handler)).IsFalse();
    }

    [TestCase]
    public void ChangesDuringDispatchApplyFromNextPublish()
    {
        var bus = new EventBus();
        var log = new List<string>();
        EventCallback<Hit> late = (in Hit _) => log.Add("late");
        EventCallback<Hit> second = (in Hit _) => log.Add("second");
        EventCallback<Hit> first = null!;
        first = (in Hit _) =>
        {
            log.Add("first");
            bus.Unsubscribe(second); // removed mid-dispatch: still runs this time
            bus.Subscribe(late);     // added mid-dispatch: runs from next publish
        };
        bus.Subscribe(first);
        bus.Subscribe(second);

        bus.Publish(new Hit());
        AssertThat(log).ContainsExactly("first", "second");

        log.Clear();
        bus.Unsubscribe(first);
        bus.Publish(new Hit());
        AssertThat(log).ContainsExactly("late");
    }

    [TestCase]
    public void HandlerExceptionPropagates()
    {
        var bus = new EventBus();
        bus.Subscribe((in Hit _) => throw new InvalidOperationException("boom"));
        AssertThrown(() => bus.Publish(new Hit())).IsInstanceOf<InvalidOperationException>();
    }

    [TestCase]
    public void PublishDoesNotAllocate()
    {
        var bus = new EventBus();
        float total = 0;
        bus.Subscribe((in Hit e) => total += e.Damage);
        bus.Subscribe((in Killed _) => total += 1);
        bus.Publish(new Hit(0, 1f)); // warm up (JIT, static type ids)
        bus.Publish(new Killed(0));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            bus.Publish(new Hit(i, 1f));
            bus.Publish(new Killed(i));
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        AssertThat(allocated).IsEqual(0L);
        AssertThat(total).IsEqual(20_002f);
    }
}
