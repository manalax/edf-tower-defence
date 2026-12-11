namespace Bulwark.Tests.Presentation;

using System;
using Bulwark.Presentation;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

[TestSuite]
public class SwarmChunksTest
{
#pragma warning disable GdUnit0501 // Godot math structs only
    [TestCase]
    public void GridCoversTheMapIn64mChunks()
    {
        var chunks = new SwarmChunks(-256, -256, 255, 255, 64f, -5f, 45f, 2f);
        AssertThat(chunks.ChunksX).IsEqual(8);
        AssertThat(chunks.ChunksZ).IsEqual(8);
        AssertThat(chunks.Count).IsEqual(64);
        AssertThat(chunks.IndexOf(-256, -256)).IsEqual(0);
        AssertThat(chunks.IndexOf(254, 254)).IsEqual(63);
        AssertThat(chunks.IndexOf(-200, -100)).IsEqual(2 * 8 + 0);
    }

    [TestCase]
    public void EveryPointLiesInsideItsChunkAabbIncludingClampedOnes()
    {
        var chunks = new SwarmChunks(-256, -256, 255, 255, 64f, -5f, 45f, 2f);
        var rng = new Random(5);
        for (int i = 0; i < 5000; i++)
        {
            var p = new Vector3((float)rng.NextDouble() * 800 - 400, (float)rng.NextDouble() * 50 - 5, (float)rng.NextDouble() * 800 - 400);
            var box = chunks.AabbOf(chunks.IndexOf(p.X, p.Z));
            AssertThat(box.HasPoint(p)).OverrideFailureMessage($"{p} not in {box}").IsTrue();
        }
    }

    [TestCase]
    public void AabbIsTightWithMargin()
    {
        var chunks = new SwarmChunks(-256, -256, 255, 255, 64f, -5f, 45f, 2f);
        var box = chunks.AabbOf(chunks.IndexOf(10, 10)); // an interior chunk: x 0..64, z 0..64
        AssertThat(box.Position.X).IsEqual(-2f);
        AssertThat(box.Size.X).IsEqual(68f);
        AssertThat(box.Position.Y).IsEqual(-7f);
        AssertThat(box.Size.Y).IsEqual(54f);
    }
#pragma warning restore GdUnit0501
}
