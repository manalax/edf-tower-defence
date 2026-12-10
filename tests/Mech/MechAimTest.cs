namespace Bulwark.Tests.Mech;

using System;
using Bulwark.Mech;
using GdUnit4;
using static GdUnit4.Assertions;

[TestSuite]
public class MechAimTest
{
    private static readonly MechMovementStats Stats = MechMovementStats.Default;

    [TestCase]
    public void PitchIsClampedTo60Degrees()
    {
        var aim = new MechAim();
        aim.ApplyLook(0, 10f, 0, Stats);
        AssertThat(aim.Pitch).IsEqualApprox(MechMovementStats.Deg(60), 1e-5f);
        aim.ApplyLook(0, -20f, 0, Stats);
        AssertThat(aim.Pitch).IsEqualApprox(MechMovementStats.Deg(-60), 1e-5f);
    }

    [TestCase]
    public void YawLeadIsClampedRelativeToBody()
    {
        var aim = new MechAim();
        aim.ApplyLook(MechMovementStats.Deg(30), 0, bodyYaw: 0, Stats);
        AssertThat(aim.Yaw).IsEqualApprox(MechMovementStats.Deg(30), 1e-5f);

        aim.ApplyLook(MechMovementStats.Deg(100), 0, bodyYaw: 0, Stats);
        AssertThat(aim.Yaw).IsEqualApprox(Stats.MaxAimLead, 1e-5f);

        // The body catches up; further look input can lead again from the new body yaw.
        aim.ApplyLook(MechMovementStats.Deg(30), 0, bodyYaw: Stats.MaxAimLead, Stats);
        AssertThat(aim.Yaw).IsEqualApprox(Stats.MaxAimLead + MechMovementStats.Deg(30), 1e-5f);
    }

    [TestCase]
    public void LeadClampWorksAcrossTheSeam()
    {
        var aim = new MechAim();
        aim.Reset(MathF.PI - 0.05f);
        aim.ApplyLook(0.5f, 0, bodyYaw: MathF.PI - 0.05f, Stats);
        AssertThat(MechMotor.AngleDelta(MathF.PI - 0.05f, aim.Yaw)).IsEqualApprox(0.5f, 1e-4f);
        AssertThat(aim.Yaw >= -MathF.PI && aim.Yaw <= MathF.PI).IsTrue();
    }

    [TestCase]
    public void ConstrainPullsAimBackWhenBodyFallsBehind()
    {
        var aim = new MechAim();
        aim.Reset(MechMovementStats.Deg(90));
        aim.Constrain(bodyYaw: 0, Stats);
        AssertThat(aim.Yaw).IsEqualApprox(Stats.MaxAimLead, 1e-5f);
    }
}
