namespace Bulwark.Net;

using System;
using System.Buffers.Binary;
using System.Text;
using Godot;

/// <summary>Thrown when a packet is shorter than its contents claim. Network input is untrusted.</summary>
public sealed class NetReadException : Exception
{
    public NetReadException(string message) : base(message) { }
}

/// <summary>Little-endian binary reader over a span. Bounds-checked: underflow throws <see cref="NetReadException"/>.</summary>
public ref struct NetReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ReadOnlySpan<byte> _data;

    public NetReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        Position = 0;
    }

    public int Position { get; private set; }

    public readonly int Remaining => _data.Length - Position;

    public byte ReadByte() => Take(1)[0];

    public bool ReadBool() => ReadByte() switch
    {
        0 => false,
        1 => true,
        _ => throw new NetReadException("Invalid bool value."),
    };

    public ushort ReadUShort() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public short ReadShort() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));

    public uint ReadUInt() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public int ReadInt() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public long ReadLong() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));

    public float ReadFloat() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

    public Vector2 ReadVector2() => new(ReadFloat(), ReadFloat());

    public Vector3 ReadVector3() => new(ReadFloat(), ReadFloat(), ReadFloat());

    public string ReadString()
    {
        int length = ReadUShort();
        var bytes = Take(length);
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new NetReadException("Invalid UTF-8 string.");
        }
    }

    public ReadOnlySpan<byte> ReadBytes(int count) => Take(count);

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > Remaining)
            throw new NetReadException($"Read of {count} bytes at {Position} overruns packet of {_data.Length} bytes.");
        var span = _data.Slice(Position, count);
        Position += count;
        return span;
    }
}
