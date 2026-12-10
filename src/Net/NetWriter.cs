namespace Bulwark.Net;

using System;
using System.Buffers.Binary;
using System.Text;
using Godot;

/// <summary>
/// Little-endian binary writer over a reusable, growable buffer. Call <see cref="Reset"/> and reuse
/// one instance per sender so steady-state writing does not allocate.
/// </summary>
public sealed class NetWriter
{
    public const int MaxStringBytes = ushort.MaxValue;

    private byte[] _buffer;

    public NetWriter(int initialCapacity = 256) => _buffer = new byte[Math.Max(16, initialCapacity)];

    public int Length { get; private set; }

    public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, Length);

    public void Reset() => Length = 0;

    public void WriteByte(byte value) => Take(1)[0] = value;

    public void WriteBool(bool value) => WriteByte(value ? (byte)1 : (byte)0);

    public void WriteUShort(ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Take(2), value);

    public void WriteShort(short value) => BinaryPrimitives.WriteInt16LittleEndian(Take(2), value);

    public void WriteUInt(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), value);

    public void WriteInt(int value) => BinaryPrimitives.WriteInt32LittleEndian(Take(4), value);

    public void WriteLong(long value) => BinaryPrimitives.WriteInt64LittleEndian(Take(8), value);

    public void WriteFloat(float value) => BinaryPrimitives.WriteSingleLittleEndian(Take(4), value);

    public void WriteVector2(Vector2 v)
    {
        WriteFloat(v.X);
        WriteFloat(v.Y);
    }

    public void WriteVector3(Vector3 v)
    {
        WriteFloat(v.X);
        WriteFloat(v.Y);
        WriteFloat(v.Z);
    }

    /// <summary>UTF-8 string with a u16 byte-length prefix. Intended for stable def IDs, not chat logs.</summary>
    public void WriteString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        int byteCount = Encoding.UTF8.GetByteCount(value);
        if (byteCount > MaxStringBytes) throw new ArgumentException("String too long for the wire format.", nameof(value));
        WriteUShort((ushort)byteCount);
        Encoding.UTF8.GetBytes(value, Take(byteCount));
    }

    public void WriteBytes(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Take(bytes.Length));

    private Span<byte> Take(int count)
    {
        int needed = Length + count;
        if (needed > _buffer.Length)
            Array.Resize(ref _buffer, Math.Max(needed, _buffer.Length * 2));
        var span = _buffer.AsSpan(Length, count);
        Length = needed;
        return span;
    }
}
