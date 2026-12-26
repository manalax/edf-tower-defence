namespace Bulwark.Mech;

using System;
using Godot;

/// <summary>One swarm enemy touching the mech (input to <see cref="CrowdBlocking"/>).</summary>
public struct CrowdContact
{
    /// <summary>Body centre.</summary>
    public Vector3 Position;

    public float Radius;

    /// <summary>Body centre height above its feet (the body top ≈ centre + half of this).</summary>
    public float Height;
}

/// <summary>
/// Swarm vs mech (F2.6, owner decision "the mech can be blocked"): enemies never overlap the mech; walking into a
/// dense crowd stops it, hold-boost shoves through moderate crowds, a quick-boost dash ploughs through anything,
/// and a mech airborne above the enemies' tops ignores them. Contacts beside or behind the move never block, so
/// a ring of biters doesn't pin a mech that walks away from them. Pure and allocation-free.
/// </summary>
public static class CrowdBlocking
{
    /// <summary>
    /// Body radius that counts as one contact; bigger bodies resist in proportion to their radius (the crowd's
    /// face width), so scaling enemies up doesn't let a walking mech through a ring of fewer, larger bodies.
    /// </summary>
    public const float ReferenceRadius = 0.8f;

    /// <summary>How many directly-ahead reference-size contacts each mode can shove aside.</summary>
    public const float WalkPush = 2f;
    public const float BoostPush = 8f;

    /// <summary>How far a contact must be ahead of the mech (cos of the angle) to resist the move.</summary>
    public const float AheadCos = 0.2f;

    /// <summary>
    /// Adjusts the mech's horizontal velocity for the contacts. Returns true if the crowd was shoved (the caller
    /// moves each contact out of the mech's radius, see <see cref="PushOut"/>); false if it blocked or nothing
    /// was in the way.
    /// </summary>
    /// <param name="resistance">Count of contacts ahead, weighted by how directly ahead and how big they are.</param>
    public static bool Resolve(Vector3 feet, float mechRadius, ref Vector3 velocity, bool boosting, bool dashing,
        ReadOnlySpan<CrowdContact> contacts, out float resistance)
    {
        resistance = 0f;
        float hs = MathF.Sqrt(velocity.X * velocity.X + velocity.Z * velocity.Z);
        if (hs < 1e-3f || contacts.Length == 0) return false;
        float mx = velocity.X / hs, mz = velocity.Z / hs;
        float ax = 0f, az = 0f;
        for (int i = 0; i < contacts.Length; i++)
        {
            ref readonly var c = ref contacts[i];
            if (feet.Y > c.Position.Y + c.Height * 0.5f) continue; // airborne above it
            float dx = c.Position.X - feet.X, dz = c.Position.Z - feet.Z;
            float d = MathF.Sqrt(dx * dx + dz * dz);
            if (d < 1e-4f) continue;
            float ahead = (dx * mx + dz * mz) / d;
            if (ahead <= 0f) continue;
            // The crowd's face (blocking normal) comes from every contact in front, unweighted, so a diagonal move
            // into a flat crowd slides along it instead of stopping dead.
            ax += dx / d;
            az += dz / d;
            if (ahead > AheadCos) resistance += ahead * (c.Radius > 0f ? c.Radius / ReferenceRadius : 1f);
        }
        if (resistance <= 0f) return false;
        float push = dashing ? float.PositiveInfinity : boosting ? BoostPush : WalkPush;
        if (resistance <= push) return true; // shove through
        // Blocked: remove the velocity component into the crowd (scaled by how far over the push strength it is).
        float al = MathF.Sqrt(ax * ax + az * az);
        if (al < 1e-4f) return false;
        float nx = ax / al, nz = az / al;
        float into = velocity.X * nx + velocity.Z * nz;
        if (into <= 0f) return false;
        float keep = Math.Clamp(push / resistance - 0.5f, 0f, 1f); // fully stopped at 2× the push strength
        velocity.X -= into * nx * (1f - keep);
        velocity.Z -= into * nz * (1f - keep);
        return false;
    }

    /// <summary>The shove that moves a contact just outside the mech (horizontal, away from its feet).</summary>
    public static Vector3 PushOut(Vector3 feet, float mechRadius, in CrowdContact c, Vector3 mechVelocity, float dt)
    {
        float dx = c.Position.X - feet.X, dz = c.Position.Z - feet.Z;
        float d = MathF.Sqrt(dx * dx + dz * dz);
        float ux = d > 1e-4f ? dx / d : 1f, uz = d > 1e-4f ? dz / d : 0f;
        // Where the mech will be next step, so it never overlaps after moving.
        float ahead = MathF.Max(0f, (mechVelocity.X * ux + mechVelocity.Z * uz) * dt);
        float need = mechRadius + c.Radius - d + ahead;
        return need > 0f ? new Vector3(ux * need, 0f, uz * need) : Vector3.Zero;
    }
}
