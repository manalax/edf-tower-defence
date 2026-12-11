namespace Bulwark.Tests.Presentation;

using System;
using Bulwark.Presentation;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

[TestSuite]
public class InstanceWriterTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void LayoutMatchesTransform3DRowMajorPlusCustom()
    {
        var buf = new float[16];
        foreach (float yaw in new[] { 0f, 0.7f, -2.4f, MathF.PI })
        {
            var origin = new Vector3(3, -1, 7.5f);
            InstanceWriter.WriteYaw(buf, origin, yaw, new Vector4(0.1f, 0.2f, 0.3f, 0.4f));
            var t = new Transform3D(Basis.FromEuler(new Vector3(0, yaw, 0)), origin);
            float[] expected =
            {
                t.Basis.X.X, t.Basis.Y.X, t.Basis.Z.X, t.Origin.X,
                t.Basis.X.Y, t.Basis.Y.Y, t.Basis.Z.Y, t.Origin.Y,
                t.Basis.X.Z, t.Basis.Y.Z, t.Basis.Z.Z, t.Origin.Z,
            };
            for (int i = 0; i < 12; i++) AssertThat(buf[i]).IsEqualApprox(expected[i], 1e-5f);
            AssertThat(buf[12]).IsEqual(0.1f);
            AssertThat(buf[15]).IsEqual(0.4f);
        }
    }

    [TestCase]
    public void LerpAngleTakesTheShortArc()
    {
        AssertThat(InstanceWriter.LerpAngle(MathF.PI - 0.1f, -MathF.PI + 0.1f, 0.5f)).IsEqualApprox(MathF.PI, 1e-5f);
        AssertThat(InstanceWriter.LerpAngle(0f, 1f, 0.25f)).IsEqualApprox(0.25f, 1e-6f);
    }

    [TestCase]
    public void JitterIsStableBoundedAndVaried()
    {
        AssertThat(InstanceWriter.Jitter(42)).IsEqual(InstanceWriter.Jitter(42));
        float min = 1, max = -1;
        for (uint id = 1; id < 2000; id++)
        {
            float j = InstanceWriter.Jitter(id);
            AssertThat(j >= -1f && j <= 1f).IsTrue();
            min = MathF.Min(min, j);
            max = MathF.Max(max, j);
        }
        AssertThat(max - min).IsGreater(1.8f);
    }

    [TestCase]
    public void WriteDoesNotAllocate()
    {
        var buf = new float[16 * 64];
        InstanceWriter.WriteYaw(buf, Vector3.One, 1f, Vector4.Zero);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) InstanceWriter.WriteYaw(buf.AsSpan((i % 64) * 16, 16), Vector3.One, i, Vector4.One);
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
    }
#pragma warning restore GdUnit0501
}
