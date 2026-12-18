namespace Bulwark.Tests.Presentation;

using System;
using System.Linq;
using Bulwark.Presentation;
using Bulwark.Sim.Swarm;
using Bulwark.Sim.World;
using Bulwark.Tests.Sim.Swarm;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F5.5: radar binning (rotation, range, dots vs blobs, kinds); pure.</summary>
#pragma warning disable GdUnit0501 // Godot math structs only; no engine needed
[TestSuite]
public class RadarSnapshotTest
{
    private static readonly EnemyStats Ranged = EnemySimTest.Skitter with { Id = "enemy.spitter", AttackKind = AttackKind.Ranged };

    private static EnemySim Sim() => new(new EnemyTypeTable(new[] { EnemySimTest.Skitter, Ranged }), new SimWorld(), null);

    private const float North = 0f;              // facing −Z
    private const float East = -MathF.PI * 0.5f; // facing +X

    [TestCase]
    public void FacingUpMapsBearingAndDistance()
    {
        var e = Sim();
        e.Spawn(0, new Vector3(10, 0, -50)); // 50 m ahead, 10 m right
        var r = new RadarSnapshot();
        r.Update(e, new Vector3(10, 0, 0), North, 150f);
        AssertThat(r.DotCount).IsEqual(1);
        AssertThat(r.Dots[0].X).IsEqualApprox(0f, 0.01f);
        AssertThat(r.Dots[0].Y).IsEqualApprox(-50f, 0.01f); // up
        var m = RadarSnapshot.ToRadar(new Vector3(10, 0, 0), North, new Vector3(20, 0, 0));
        AssertThat(m.X).IsEqualApprox(10f, 0.01f); // right
    }

    [TestCase]
    public void RotatesWithTheViewer()
    {
        var e = Sim();
        e.Spawn(0, new Vector3(0, 0, -50)); // north
        var r = new RadarSnapshot();
        r.Update(e, Vector3.Zero, East, 150f);
        AssertThat(r.Dots[0].X).IsEqualApprox(-50f, 0.01f); // facing east, north is on the left
        AssertThat(r.Dots[0].Y).IsEqualApprox(0f, 0.01f);
    }

    [TestCase]
    public void OutOfRangeIsExcluded()
    {
        var e = Sim();
        e.Spawn(0, new Vector3(0, 0, -149));
        e.Spawn(0, new Vector3(0, 0, -151));
        var r = new RadarSnapshot();
        r.Update(e, Vector3.Zero, North, 150f);
        AssertThat(r.InRange).IsEqual(1);
        AssertThat(r.DotCount).IsEqual(1);
    }

    [TestCase]
    public void KindsMarkRangedAndGuards()
    {
        var e = Sim();
        e.Spawn(0, new Vector3(0, 0, -10));
        e.Spawn(1, new Vector3(0, 0, -20));
        e.SpawnGuard(0, new Vector3(0, 0, -30), 1, new Vector3(0, 0, -30), 25f);
        var r = new RadarSnapshot();
        r.Update(e, Vector3.Zero, North, 150f);
        var kinds = Enumerable.Range(0, r.DotCount).ToDictionary(i => (int)MathF.Round(-r.Dots[i].Y), i => r.DotKinds[i]);
        AssertThat(kinds[10]).IsEqual((byte)0);
        AssertThat(kinds[20]).IsEqual((byte)1);
        AssertThat(kinds[30]).IsEqual((byte)2);
    }

    [TestCase]
    public void CrowdsBecomeBlobsAndEveryEnemyIsCounted()
    {
        var e = Sim();
        var rng = new Random(3);
        for (int i = 0; i < 1000; i++) e.Spawn(0, new Vector3(40 + (float)rng.NextDouble() * 10, 0, -60 + (float)rng.NextDouble() * 10));
        for (int i = 0; i < 3; i++) e.Spawn(0, new Vector3(-100 + 30 * i, 0, 60)); // sparse stragglers
        var r = new RadarSnapshot();
        r.Update(e, Vector3.Zero, North, 150f);
        AssertThat(r.InRange).IsEqual(1003);
        AssertThat(r.BlobCount).IsGreater(0);
        AssertThat(r.DotCount).IsLessEqual(RadarSnapshot.DotCap);
        float blobWeight = Enumerable.Range(0, r.BlobCount).Sum(i => r.Blobs[i].Z);
        AssertThat((int)blobWeight + r.DotCount).IsEqual(1003);
        AssertThat(r.DotCount).IsGreaterEqual(3); // stragglers stay dots
    }
}
#pragma warning restore GdUnit0501
