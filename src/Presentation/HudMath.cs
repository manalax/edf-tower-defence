namespace Bulwark.Presentation;

using System;

/// <summary>
/// Screen-space maths shared by the GDScript HUD (which mirrors it) and tests. Pure.
/// </summary>
public static class HudMath
{
    /// <summary>
    /// Half-size in pixels of the FCS lock box on screen: a box of angular half-extent
    /// <paramref name="halfAngle"/> (radians) seen through a camera with vertical FOV
    /// <paramref name="verticalFovDegrees"/> on a viewport <paramref name="viewportHeight"/> pixels tall.
    /// </summary>
    public static float LockBoxHalfPixels(float halfAngle, float verticalFovDegrees, float viewportHeight)
    {
        float tanHalfFov = MathF.Tan(verticalFovDegrees * MathF.PI / 360f);
        return MathF.Tan(halfAngle) / tanHalfFov * (viewportHeight * 0.5f);
    }
}
