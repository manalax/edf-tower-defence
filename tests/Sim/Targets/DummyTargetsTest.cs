namespace Bulwark.Tests.Sim.Targets;

using System;
using Bulwark.Sim.Targets;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

[TestSuite]
public class DummyTargetsTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void StaticDummyStaysPut()
    {
        var d = new DummyTargets();
        int i = d.Add(new Vector3(1, 2, 3));
        for (int k = 0; k < 60; k++) d.Step(1f / 30f);
        AssertThat(d.Position[i] == new Vector3(1, 2, 3)).IsTrue();
        AssertThat(d.Velocity[i] == Vector3.Zero).IsTrue();
    }

    [TestCase]
    public void MovingDummyPingPongsWithinItsSpan()
    {
        var d = new DummyTargets();
        int i = d.Add(new Vector3(0, 2, 0), Vector3.Right, speed: 8f, halfSpan: 12f);
        float minX = 0, maxX = 0;
        bool sawNegativeVelocity = false;
        for (int k = 0; k < 300; k++) // 10 s = several round trips
        {
            d.Step(1f / 30f);
            minX = MathF.Min(minX, d.Position[i].X);
            maxX = MathF.Max(maxX, d.Position[i].X);
            AssertThat(MathF.Abs(d.Velocity[i].X)).IsEqualApprox(8f, 1e-4f);
            sawNegativeVelocity |= d.Velocity[i].X < 0;
            AssertThat(d.Position[i].DistanceTo(d.PrevPosition[i])).IsLessEqual(8f / 30f + 1e-4f);
        }
        AssertThat(minX).IsEqualApprox(-12f, 0.3f);
        AssertThat(maxX).IsEqualApprox(12f, 0.3f);
        AssertThat(sawNegativeVelocity).IsTrue();
    }

    [TestCase]
    public void RegistryFindsDummiesById()
    {
        var d = new DummyTargets();
        d.Add(Vector3.Zero);
        int second = d.Add(new Vector3(5, 0, 0));
        var registry = new TargetRegistry();
        registry.Add(d);
        AssertThat(registry.Count).IsEqual(2);
        AssertThat(registry.TryGetById(DummyTargets.IdOf(second), out var c)).IsTrue();
        AssertThat(c.Position.X).IsEqual(5f);
        AssertThat(registry.TryGetById(42, out _)).IsFalse();
        AssertThrown(() => registry.Add(d)).IsInstanceOf<InvalidOperationException>();
    }
#pragma warning restore GdUnit0501
}
