namespace Bulwark.Tests.Core;

using System;
using Bulwark.Core;
using GdUnit4;
using static GdUnit4.Assertions;

[TestSuite]
public class ServiceLocatorTest
{
    private interface IFoo { }
    private sealed class Foo : IFoo { }

    [TestCase]
    public void RegisteredServiceCanBeResolved()
    {
        var services = new ServiceLocator();
        var bus = new EventBus();
        services.Register(bus);
        AssertThat(services.Get<EventBus>()).IsSame(bus);
        AssertThat(services.Has<EventBus>()).IsTrue();
    }

    [TestCase]
    public void ServicesAreKeyedByRegisteredType()
    {
        var services = new ServiceLocator();
        var foo = new Foo();
        services.Register<IFoo>(foo);
        AssertThat((object)services.Get<IFoo>()).IsSame(foo);
        AssertThat(services.TryGet<Foo>(out _)).IsFalse();
    }

    [TestCase]
    public void MissingServiceThrowsAndTryGetFails()
    {
        var services = new ServiceLocator();
        AssertThrown(() => services.Get<EventBus>()).IsInstanceOf<InvalidOperationException>();
        AssertThat(services.TryGet<EventBus>(out _)).IsFalse();
    }

    [TestCase]
    public void DuplicateRegistrationThrows()
    {
        var services = new ServiceLocator();
        services.Register(new EventBus());
        AssertThrown(() => services.Register(new EventBus())).IsInstanceOf<InvalidOperationException>();
    }

    [TestCase]
    public void UnregisterRemovesService()
    {
        var services = new ServiceLocator();
        services.Register(new EventBus());
        AssertThat(services.Unregister<EventBus>()).IsTrue();
        AssertThat(services.Has<EventBus>()).IsFalse();
    }
}
