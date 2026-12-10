namespace Bulwark.Tests.UI;

using System;
using Bulwark.Presentation;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>F1.8: the on-screen lock box size formula (mirrored by hud_center.gd).</summary>
[TestSuite]
public class HudMathTest
{
    [TestCase]
    public void LockBoxEdgeProjectsWhereTheFormulaSays()
    {
        // A point at the box's angular edge, seen through a pinhole camera: screen offset = f·tan(angle),
        // with f = (h/2) / tan(fov/2). That is exactly the formula.
        const float half = 0.2853f;   // ≈16.4°, the Warden body's lock box
        const float fov = 80f, h = 1080f;
        float f = h * 0.5f / MathF.Tan(fov * MathF.PI / 360f);
        AssertThat(HudMath.LockBoxHalfPixels(half, fov, h)).IsEqualApprox(f * MathF.Tan(half), 1e-3f);
    }

    [TestCase]
    public void BoxGrowsWithNarrowerFovAndScalesWithHeight()
    {
        float thirdPerson = HudMath.LockBoxHalfPixels(0.2853f, 80f, 1080f);
        float firstPerson = HudMath.LockBoxHalfPixels(0.2853f, 70f, 1080f);
        AssertThat(firstPerson).IsGreater(thirdPerson);
        AssertThat(HudMath.LockBoxHalfPixels(0.2853f, 80f, 2160f)).IsEqualApprox(thirdPerson * 2f, 1e-3f);
        // With a 0.35 lock box at the 80° reference FOV, the box spans 35% of the screen height.
        float tanHalf = 0.35f * MathF.Tan(40f * MathF.PI / 180f);
        AssertThat(HudMath.LockBoxHalfPixels(MathF.Atan(tanHalf), 80f, 1080f) * 2f / 1080f).IsEqualApprox(0.35f, 1e-4f);
    }
}
