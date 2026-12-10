namespace Bulwark.Mech;

using System;

/// <summary>
/// The local pilot's aim (what the camera looks at). Updated every frame from mouse/stick so the
/// camera responds instantly; sent to the host in each <c>PlayerInputCommand</c>.
/// The aim may lead the body's yaw by at most <see cref="MechMovementStats.MaxAimLead"/>: at the
/// limit the camera stops and the body (turning at its capped rate) catches up (GDD §3.4).
/// </summary>
public sealed class MechAim
{
    public float Yaw { get; private set; }

    public float Pitch { get; private set; }

    public void Reset(float yaw, float pitch = 0f)
    {
        Yaw = MechMotor.WrapAngle(yaw);
        Pitch = pitch;
    }

    /// <param name="deltaYaw">Yaw change in radians (+ turns left).</param>
    /// <param name="deltaPitch">Pitch change in radians (+ looks up).</param>
    /// <param name="bodyYaw">The mech body's current yaw.</param>
    public void ApplyLook(float deltaYaw, float deltaPitch, float bodyYaw, in MechMovementStats stats)
    {
        Pitch = Math.Clamp(Pitch + deltaPitch, -stats.PitchLimit, stats.PitchLimit);
        float lead = MechMotor.AngleDelta(bodyYaw, Yaw + deltaYaw);
        lead = Math.Clamp(lead, -stats.MaxAimLead, stats.MaxAimLead);
        Yaw = MechMotor.WrapAngle(bodyYaw + lead);
    }

    /// <summary>Re-applies the lead clamp after the body moved (call once per frame even without input).</summary>
    public void Constrain(float bodyYaw, in MechMovementStats stats) => ApplyLook(0f, 0f, bodyYaw, stats);
}
