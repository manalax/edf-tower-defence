namespace Bulwark.Tests.Net;

using Bulwark.Net;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

[TestSuite]
public class NetSerializationTest
{
    // Godot math structs (Vector2/Vector3) are plain managed value types and need no engine;
    // the analyzer's heuristic flags any Godot-type construction, so suppress it for this test only.
#pragma warning disable GdUnit0501
    [TestCase]
    public void PrimitivesRoundTrip()
    {
        var w = new NetWriter(16);
        w.WriteByte(0xAB);
        w.WriteBool(true);
        w.WriteBool(false);
        w.WriteUShort(65535);
        w.WriteShort(-1234);
        w.WriteUInt(0xDEADBEEF);
        w.WriteInt(int.MinValue);
        w.WriteLong(long.MaxValue);
        w.WriteFloat(-3.5f);
        w.WriteVector2(new Vector2(1.5f, -2f));
        w.WriteVector3(new Vector3(10f, 20.25f, -30f));
        w.WriteString("weapon.assault_rifle");
        w.WriteString("");
        w.WriteString("ünïcødé ✓");

        var r = new NetReader(w.WrittenSpan);
        AssertThat(r.ReadByte()).IsEqual((byte)0xAB);
        AssertThat(r.ReadBool()).IsTrue();
        AssertThat(r.ReadBool()).IsFalse();
        AssertThat(r.ReadUShort()).IsEqual((ushort)65535);
        AssertThat(r.ReadShort()).IsEqual((short)-1234);
        AssertThat(r.ReadUInt()).IsEqual(0xDEADBEEF);
        AssertThat(r.ReadInt()).IsEqual(int.MinValue);
        AssertThat(r.ReadLong()).IsEqual(long.MaxValue);
        AssertThat(r.ReadFloat()).IsEqual(-3.5f);
        AssertThat(r.ReadVector2() == new Vector2(1.5f, -2f)).IsTrue();
        AssertThat(r.ReadVector3() == new Vector3(10f, 20.25f, -30f)).IsTrue();
        AssertThat(r.ReadString()).IsEqual("weapon.assault_rifle");
        AssertThat(r.ReadString()).IsEqual("");
        AssertThat(r.ReadString()).IsEqual("ünïcødé ✓");
        AssertThat(r.Remaining).IsEqual(0);
    }
#pragma warning restore GdUnit0501

    [TestCase]
    public void WritesLittleEndian()
    {
        var w = new NetWriter();
        w.WriteUShort(0x0102);
        w.WriteInt(0x03040506);
        AssertThat(w.WrittenSpan.ToArray()).ContainsExactly((byte)0x02, (byte)0x01, (byte)0x06, (byte)0x05, (byte)0x04, (byte)0x03);
    }

    [TestCase]
    public void ResetReusesBuffer()
    {
        var w = new NetWriter();
        w.WriteInt(42);
        w.Reset();
        AssertThat(w.Length).IsEqual(0);
        w.WriteByte(7);
        AssertThat(w.WrittenSpan.ToArray()).ContainsExactly((byte)7);
    }

    [TestCase]
    public void ReadingPastEndThrows()
    {
        var bytes = new byte[] { 1, 2, 3 };
        AssertThrown(() =>
        {
            var r = new NetReader(bytes);
            r.ReadInt();
        }).IsInstanceOf<NetReadException>();
    }

    [TestCase]
    public void StringLengthPrefixBeyondPacketThrows()
    {
        var w = new NetWriter();
        w.WriteUShort(500); // claims 500 bytes, provides 2
        w.WriteByte(65);
        w.WriteByte(66);
        var bytes = w.WrittenSpan.ToArray();
        AssertThrown(() =>
        {
            var r = new NetReader(bytes);
            r.ReadString();
        }).IsInstanceOf<NetReadException>();
    }

    [TestCase]
    public void InvalidBoolAndUtf8Throw()
    {
        AssertThrown(() =>
        {
            var r = new NetReader(new byte[] { 2 });
            r.ReadBool();
        }).IsInstanceOf<NetReadException>();
        AssertThrown(() =>
        {
            var r = new NetReader(new byte[] { 1, 0, 0xFF });
            r.ReadString();
        }).IsInstanceOf<NetReadException>();
    }
}
