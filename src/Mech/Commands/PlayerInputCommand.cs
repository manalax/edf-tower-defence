namespace Bulwark.Mech.Commands;

using System;
using Bulwark.Net;
using Bulwark.Net.Commands;
using Godot;

/// <summary>Button bits carried by <see cref="PlayerInputCommand"/>. Append only.</summary>
[Flags]
public enum MechButtons : ushort
{
    None = 0,

    /// <summary>Jump was pressed at least once since the previous command.</summary>
    Jump = 1 << 0,

    /// <summary>Boost is held (state, sent every tick while held).</summary>
    Boost = 1 << 1,

    /// <summary>Quick-boost was pressed at least once since the previous command.</summary>
    QuickBoost = 1 << 2,

    /// <summary>Right-arm trigger held (state).</summary>
    FireRight = 1 << 3,

    /// <summary>Left-arm trigger held (state).</summary>
    FireLeft = 1 << 4,

    /// <summary>Lock-cycle was pressed at least once since the previous command (FCS, F1.6).</summary>
    CycleLock = 1 << 5,

    /// <summary>Shoulder trigger was pressed at least once since the previous command (salvo, F1.7).</summary>
    FireShoulder = 1 << 6,

    /// <summary>Reload was pressed at least once since the previous command (F1.7).</summary>
    Reload = 1 << 7,

    /// <summary>Jump is held (state, sent every tick while held): fires the jump jets in the air.</summary>
    JumpHeld = 1 << 8,
}

/// <summary>
/// The pilot's movement/aim intent for one sim tick, sent by the local client at 30 Hz
/// (ARCHITECTURE §3 rule 1, §8.2). The host validates it and hands it to the sender's mech.
/// </summary>
public struct PlayerInputCommand : ICommand
{
    /// <summary>Client sim tick the input was sampled on (for prediction/reconciliation in M6).</summary>
    public uint ClientTick;

    /// <summary>Strafe right (+) / left (−), −1..1.</summary>
    public float MoveX;

    /// <summary>Forward (+) / back (−), −1..1.</summary>
    public float MoveForward;

    public float AimYaw;
    public float AimPitch;
    public MechButtons Buttons;

    /// <summary>World point under the pilot's crosshair (client camera raycast); weapons converge on it.</summary>
    public Vector3 AimPoint;

    public readonly void Serialize(NetWriter writer)
    {
        writer.WriteUInt(ClientTick);
        writer.WriteFloat(MoveX);
        writer.WriteFloat(MoveForward);
        writer.WriteFloat(AimYaw);
        writer.WriteFloat(AimPitch);
        writer.WriteUShort((ushort)Buttons);
        writer.WriteVector3(AimPoint);
    }

    public void Deserialize(ref NetReader reader)
    {
        ClientTick = reader.ReadUInt();
        MoveX = reader.ReadFloat();
        MoveForward = reader.ReadFloat();
        AimYaw = reader.ReadFloat();
        AimPitch = reader.ReadFloat();
        Buttons = (MechButtons)reader.ReadUShort();
        AimPoint = reader.ReadVector3();
    }
}
