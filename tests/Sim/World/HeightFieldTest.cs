namespace Bulwark.Tests.Sim.World;

using System;
using Bulwark.Sim.World;
using GdUnit4;
using static GdUnit4.Assertions;

[TestSuite]
public class HeightFieldTest
{
    // 3x3 vertices, spacing 2, origin (-2, -2):
    //   z=-2: 0 1 2
    //   z= 0: 3 4 5
    //   z= 2: 6 7 8
    private static HeightField Grid() =>
        new(-2f, -2f, 2f, 3, 3, new float[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 });

    [TestCase]
    public void SampleAtVerticesReturnsVertexHeights()
    {
        var hf = Grid();
        AssertThat(hf.Sample(-2, -2)).IsEqual(0f);
        AssertThat(hf.Sample(0, -2)).IsEqual(1f);
        AssertThat(hf.Sample(0, 0)).IsEqual(4f);
        AssertThat(hf.Sample(2, 2)).IsEqual(8f);
        AssertThat(hf.Sample(-2, 2)).IsEqual(6f);
    }

    [TestCase]
    public void SampleInterpolatesBilinearly()
    {
        var hf = Grid();
        AssertThat(hf.Sample(-1, -2)).IsEqualApprox(0.5f, 1e-6f);  // along X
        AssertThat(hf.Sample(-2, -1)).IsEqualApprox(1.5f, 1e-6f);  // along Z
        AssertThat(hf.Sample(-1, -1)).IsEqualApprox(2f, 1e-6f);    // cell centre = mean of 0,1,3,4
        AssertThat(hf.Sample(1.5f, 0.5f)).IsEqualApprox(5.5f, 1e-6f);
    }

    [TestCase]
    public void BilinearMatchesReferenceOnNonPlanarCell()
    {
        var hf = new HeightField(0, 0, 1, 2, 2, new float[] { 0, 10, 20, 0 }); // saddle
        for (float x = 0; x <= 1f; x += 0.125f)
            for (float z = 0; z <= 1f; z += 0.125f)
            {
                float expected = 0 * (1 - x) * (1 - z) + 10 * x * (1 - z) + 20 * (1 - x) * z + 0 * x * z;
                AssertThat(hf.Sample(x, z)).IsEqualApprox(expected, 1e-5f);
            }
    }

    [TestCase]
    public void OutsideTheGridClampsToEdge()
    {
        var hf = Grid();
        AssertThat(hf.Sample(-100, -100)).IsEqual(0f);
        AssertThat(hf.Sample(100, 100)).IsEqual(8f);
        AssertThat(hf.Sample(0, 100)).IsEqual(7f);
        AssertThat(hf.Contains(0, 0)).IsTrue();
        AssertThat(hf.Contains(2.01f, 0)).IsFalse();
    }

    [TestCase]
    public void BoundsAndRange()
    {
        var hf = Grid();
        AssertThat(hf.MaxX).IsEqual(2f);
        AssertThat(hf.MaxZ).IsEqual(2f);
        AssertThat(hf.MinHeight).IsEqual(0f);
        AssertThat(hf.MaxHeight).IsEqual(8f);
    }

    [TestCase]
    public void SlopeOfInclinedPlane()
    {
        // h = x  → 45 degrees
        var heights = new float[5 * 5];
        for (int j = 0; j < 5; j++)
            for (int i = 0; i < 5; i++)
                heights[j * 5 + i] = i;
        var hf = new HeightField(0, 0, 1, 5, 5, heights);
        AssertThat(hf.SlopeDegrees(2, 2)).IsEqualApprox(45f, 1e-3f);
        var (dx, dz) = hf.Gradient(2, 2);
        AssertThat(dx).IsEqualApprox(1f, 1e-5f);
        AssertThat(dz).IsEqualApprox(0f, 1e-5f);
    }

    [TestCase]
    public void InvalidInputThrows()
    {
        AssertThrown(() => new HeightField(0, 0, 1, 2, 2, new float[3])).IsInstanceOf<ArgumentException>();
        AssertThrown(() => new HeightField(0, 0, 0, 2, 2, new float[4])).IsInstanceOf<ArgumentOutOfRangeException>();
        AssertThrown(() => new HeightField(0, 0, 1, 1, 2, new float[2])).IsInstanceOf<ArgumentOutOfRangeException>();
        AssertThrown(() => new HeightField(0, 0, 1, 2, 2, new[] { 0f, float.NaN, 0f, 0f })).IsInstanceOf<ArgumentException>();
    }

    [TestCase]
    public void SampleDoesNotAllocate()
    {
        var hf = Grid();
        float sum = hf.Sample(0, 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 10_000; k++) sum += hf.Sample(k * 0.0003f, -k * 0.0002f);
        AssertThat(GC.GetAllocatedBytesForCurrentThread() - before).IsEqual(0L);
        AssertThat(float.IsFinite(sum)).IsTrue();
    }
}
