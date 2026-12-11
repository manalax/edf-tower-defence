namespace Bulwark.Tests.Presentation;

using System;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>F2.2: the baked placeholder Skitter VAT matches its mesh and loops cleanly.</summary>
[TestSuite]
[RequireGodotRuntime]
public class VatBakeTest
{
    private const int Frames = 24;
    private const int BiteFrames = 12;

    [TestCase("skitter")]
    [TestCase("spitter")] // F2.7: second variant (acid sac, spit clip)
    public void TextureMatchesMeshAndAnimatesALoop(string kind)
    {
        var mesh = GD.Load<ArrayMesh>($"res://assets/vat/{kind}_mesh.res");
        var tex = GD.Load<Texture2D>($"res://assets/vat/{kind}_walk_vat.res");
        var arrays = mesh.SurfaceGetArrays(0);
        var positions = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var uv2 = arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
        var colors = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
        var img = tex.GetImage();
        int n = positions.Length;
        AssertThat(img.GetWidth()).IsEqual(n);
        AssertThat(img.GetHeight()).IsEqual(Frames * 2 + BiteFrames * 2);
        for (int v = 0; v < n; v++) AssertThat((int)uv2[v].X).IsEqual(v);

        float maxOffset = 0f, maxStep = 0f, wrapStep = 0f;
        for (int v = 0; v < n; v++)
        {
            for (int f = 0; f < Frames; f++)
            {
                var c = img.GetPixel(v, f);
                var off = new Vector3(c.R, c.G, c.B);
                maxOffset = MathF.Max(maxOffset, off.Length());
                var next = img.GetPixel(v, (f + 1) % Frames);
                float step = (new Vector3(next.R, next.G, next.B) - off).Length();
                if (f == Frames - 1) wrapStep = MathF.Max(wrapStep, step);
                else maxStep = MathF.Max(maxStep, step);
                var nc = img.GetPixel(v, Frames + f);
                AssertThat(new Vector3(nc.R, nc.G, nc.B).Length()).IsEqualApprox(1f, 0.01f); // unit normals
            }
        }
        AssertThat(maxOffset).IsGreater(0.1f);  // legs really move
        AssertThat(maxOffset).IsLess(0.6f);     // nothing flies off
        AssertThat(wrapStep).IsLessEqual(maxStep * 1.2f + 1e-3f); // the loop seam is as smooth as any frame step

        // Bite clip (F2.6): starts and ends at rest, moves in between (rear-up + lunge).
        float biteMax = 0f, biteEnds = 0f;
        for (int v = 0; v < n; v++)
        {
            for (int f = 0; f < BiteFrames; f++)
            {
                var c = img.GetPixel(v, Frames * 2 + f);
                float len = new Vector3(c.R, c.G, c.B).Length();
                if (f == 0 || f == BiteFrames - 1) biteEnds = MathF.Max(biteEnds, len);
                else biteMax = MathF.Max(biteMax, len);
                var nc = img.GetPixel(v, Frames * 2 + BiteFrames + f);
                AssertThat(new Vector3(nc.R, nc.G, nc.B).Length()).IsEqualApprox(1f, 0.01f);
            }
        }
        AssertThat(biteEnds).IsLess(0.01f);
        AssertThat(biteMax).IsGreater(0.3f);
        AssertThat(biteMax).IsLess(1.0f);

        int emissive = 0;
        foreach (var c in colors) if (c.A > 0.5f) emissive++;
        AssertThat(emissive).IsGreater(0); // eye glow vertices
    }
}
