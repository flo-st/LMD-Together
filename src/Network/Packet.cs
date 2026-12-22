using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Network;

internal enum PacketType : byte
{
    Snapshot = 1,
    RelayedSnapshot = 2,
    Ready = 3,
    LobbyState = 4,
    StartLevel = 5,
    HostLeftLevel = 6,
    RaceFinished = 7,
    Look = 8,
    Kick = 9,
    MenuPose = 11,
    Invited = 12,
    MeshLinks = 13,
    Banana = 14,
    BananaTaken = 15,
}

internal interface IPacketMessage
{
    PacketType Type { get; }

    void Write(ref PacketWriter packet);
}

internal static class PacketMessages
{
    public static void Send<T>(this RiderConnection session, T message, SteamId except = default)
        where T : IPacketMessage
    {
        PacketWriter packet = session.BeginPacket(message.Type);
        message.Write(ref packet);
        session.Send(packet, except);
    }

    public static void SendFromRider<T>(this RiderConnection session, T message)
        where T : IPacketMessage
    {
        PacketWriter packet = session.BeginRiderMessage(message.Type);
        message.Write(ref packet);
        session.SendRiderMessage(packet, message.Type);
    }
}

internal ref struct PacketWriter
{
    private static readonly Encoder Utf8 = Encoding.UTF8.GetEncoder();

    private readonly Span<byte> _buffer;

    public PacketWriter(Span<byte> buffer, PacketType type)
    {
        _buffer = buffer;
        Length = 0;
        WriteByte((byte) type);
    }

    public int Length { get; private set; }
    public ReadOnlySpan<byte> Written => _buffer[..Length];

    public void WriteByte(byte value) => Take(1)[0] = value;

    public void WriteBool(bool value) => WriteByte(value ? (byte) 1 : (byte) 0);

    public void WriteInt16(int value) =>
        BinaryPrimitives.WriteInt16LittleEndian(Take(2), (short) Math.Clamp(value, short.MinValue, short.MaxValue));

    public void WriteUInt16(int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(Take(2), (ushort) Math.Clamp(value, 0, ushort.MaxValue));

    public void WriteInt32(int value) => BinaryPrimitives.WriteInt32LittleEndian(Take(4), value);

    public void WriteUInt32(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), value);

    public void WriteUInt64(ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(Take(8), value);

    public void WriteSteamId(SteamId value) => WriteUInt64(value.Value);

    public void WriteSingle(float value) => BinaryPrimitives.WriteSingleLittleEndian(Take(4), value);

    public void WriteHalf(float value) => BinaryPrimitives.WriteHalfLittleEndian(Take(2), (Half) value);

    public void WriteBytes(scoped ReadOnlySpan<byte> values) => values.CopyTo(Take(values.Length));

    public void WriteBits(scoped ReadOnlySpan<bool> bits)
    {
        for (var start = 0; start < bits.Length; start += 8)
        {
            var mask = 0;

            for (var bit = 0; bit < 8 && start + bit < bits.Length; bit++)
            {
                if (bits[start + bit]) mask |= 1 << bit;
            }

            WriteByte((byte) mask);
        }
    }

    public void WriteString(string value)
    {
        Span<byte> length = Take(1);
        Span<byte> room = _buffer.Slice(Length, Math.Min(byte.MaxValue, _buffer.Length - Length));

        Utf8.Convert(value, room, true, out _, out int written, out _);
        Take(written);
        length[0] = (byte) written;
    }

    public void WriteVector(Vector3 value)
    {
        WriteSingle(value.x);
        WriteSingle(value.y);
        WriteSingle(value.z);
    }

    public void WriteSmallVector(Vector3 value)
    {
        WriteHalf(value.x);
        WriteHalf(value.y);
        WriteHalf(value.z);
    }

    public void WriteCompactRotation(Quaternion value) =>
        WriteUInt32(CompactRotation.Pack(value.x, value.y, value.z, value.w));

    private Span<byte> Take(int count)
    {
        Span<byte> span = _buffer.Slice(Length, count);
        Length += count;
        return span;
    }
}

internal ref struct PacketReader
{
    private readonly ReadOnlySpan<byte> _buffer;
    private int _position;

    public PacketReader(ReadOnlySpan<byte> buffer)
    {
        _buffer = buffer;
        _position = 0;
    }

    public int Remaining => _buffer.Length - _position;
    public ReadOnlySpan<byte> Rest => _buffer[_position..];

    public byte ReadByte() => Take(1)[0];

    public bool ReadBool() => ReadByte() != 0;

    public T ReadEnum<T>() where T : struct, Enum =>
        TryReadEnum(out T value) ? value : throw new InvalidDataException($"Unknown {typeof(T).Name} {value}");

    public T ReadEnum<T>(T fallback) where T : struct, Enum => TryReadEnum(out T value) ? value : fallback;

    public short ReadInt16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));

    public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public ulong ReadUInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

    public SteamId ReadSteamId() => new() { Value = ReadUInt64() };

    public float ReadSingle() => Finite(BinaryPrimitives.ReadSingleLittleEndian(Take(4)));

    public float ReadHalf() => Finite((float) BinaryPrimitives.ReadHalfLittleEndian(Take(2)));

    public ReadOnlySpan<byte> ReadBytes(int count) => Take(count);

    public void ReadBits(scoped Span<bool> bits)
    {
        for (var start = 0; start < bits.Length; start += 8)
        {
            byte mask = ReadByte();

            for (var bit = 0; bit < 8 && start + bit < bits.Length; bit++)
            {
                bits[start + bit] = (mask & (1 << bit)) != 0;
            }
        }
    }

    public string ReadString() => Encoding.UTF8.GetString(Take(ReadByte()));

    public int ReadCount(int maximum) => CheckCount(ReadUInt16(), maximum);

    public int ReadByteCount(int maximum) => CheckCount(ReadByte(), maximum);

    public Vector3 ReadVector() => new(ReadSingle(), ReadSingle(), ReadSingle());

    public Vector3 ReadSmallVector() => new(ReadHalf(), ReadHalf(), ReadHalf());

    public Quaternion ReadCompactRotation()
    {
        (float x, float y, float z, float w) = CompactRotation.Unpack(ReadUInt32());
        return new Quaternion(x, y, z, w);
    }

    private static int CheckCount(int count, int maximum) => count <= maximum
        ? count
        : throw new InvalidDataException($"Packet lists {count} items, at most {maximum} are allowed");

    private bool TryReadEnum<T>(out T value) where T : struct, Enum
    {
        if (Unsafe.SizeOf<T>() != 1) throw new NotSupportedException($"{typeof(T).Name} isn't byte enum");

        byte raw = ReadByte();
        value = Unsafe.As<byte, T>(ref raw);
        return Enum.IsDefined(value);
    }

    private static float Finite(float value) =>
        float.IsFinite(value) ? value : throw new InvalidDataException("Packet holds broken number");

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count > Remaining) throw new InvalidDataException("Packet ended early");

        ReadOnlySpan<byte> span = _buffer.Slice(_position, count);
        _position += count;
        return span;
    }
}

internal static class CompactRotation
{
    private const int Bits = 10;
    private const uint Mask = (1u << Bits) - 1;
    private const float Scale = Mask / 2f;
    private const float Range = 0.70710678f;

    public static uint Pack(float x, float y, float z, float w)
    {
        Span<float> components = stackalloc float[] { x, y, z, w };
        var largest = 0;

        for (var index = 1; index < 4; index++)
        {
            if (Math.Abs(components[index]) > Math.Abs(components[largest])) largest = index;
        }

        float sign = components[largest] < 0f ? -1f : 1f;
        uint packed = (uint) largest;
        var shift = 2;

        for (var index = 0; index < 4; index++)
        {
            if (index == largest) continue;

            float normalized = Math.Clamp(components[index] * sign / Range, -1f, 1f);
            packed |= (uint) MathF.Round((normalized + 1f) * Scale) << shift;
            shift += Bits;
        }

        return packed;
    }

    public static (float X, float Y, float Z, float W) Unpack(uint packed)
    {
        int largest = (int) (packed & 3);
        Span<float> components = stackalloc float[4];
        var shift = 2;
        var sum = 0f;

        for (var index = 0; index < 4; index++)
        {
            if (index == largest) continue;

            uint step = (packed >> shift) & Mask;
            components[index] = (step / Scale - 1f) * Range;
            sum += components[index] * components[index];
            shift += Bits;
        }

        components[largest] = MathF.Sqrt(Math.Max(0f, 1f - sum));
        return (components[0], components[1], components[2], components[3]);
    }
}
