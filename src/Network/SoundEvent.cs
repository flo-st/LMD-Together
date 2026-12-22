using UnityEngine;

namespace LmdTogether.Network;

internal readonly record struct SoundParameter(byte Index, float Value)
{
    public const int MaxCount = 32;
    private const float MaxValue = 65000f;
    private const float ChangeTolerance = 0.01f;

    public static void Write(
        ref PacketWriter packet,
        scoped ReadOnlySpan<SoundParameter> parameters,
        scoped ReadOnlySpan<SoundParameter> keyframe = default)
    {
        packet.WriteByte((byte) parameters.Length);
        if (parameters.Length == 0) return;

        bool isDelta = IsSameLayout(parameters, keyframe);
        packet.WriteBool(isDelta);

        if (!isDelta)
        {
            foreach (SoundParameter parameter in parameters)
            {
                packet.WriteByte(parameter.Index);
                packet.WriteHalf(Clamp(parameter.Value));
            }

            return;
        }

        Span<bool> isIncluded = stackalloc bool[parameters.Length];

        for (var index = 0; index < parameters.Length; index++)
        {
            isIncluded[index] = parameters[index].HasChangedFrom(keyframe[index]);
        }

        packet.WriteBits(isIncluded);

        for (var index = 0; index < parameters.Length; index++)
        {
            if (isIncluded[index]) packet.WriteHalf(Clamp(parameters[index].Value));
        }
    }

    public static SoundParameter[] Read(
        ref PacketReader packet,
        SoundParameter[]? reuse = null,
        SoundParameter[]? fill = null)
    {
        int count = packet.ReadByteCount(MaxCount);
        if (count == 0) return Array.Empty<SoundParameter>();

        bool isDelta = packet.ReadBool();
        SoundParameter[] parameters = reuse is not null && reuse.Length == count ? reuse : new SoundParameter[count];

        if (!isDelta)
        {
            for (var index = 0; index < count; index++)
            {
                parameters[index] = new SoundParameter(packet.ReadByte(), packet.ReadHalf());
            }

            return parameters;
        }

        Span<bool> isIncluded = stackalloc bool[count];
        packet.ReadBits(isIncluded);
        bool canFill = fill is not null && fill.Length == count;

        for (var index = 0; index < count; index++)
        {
            float value = isIncluded[index] ? packet.ReadHalf() : 0f;
            if (!canFill) continue;

            SoundParameter known = fill![index];
            parameters[index] = isIncluded[index] ? known with { Value = value } : known;
        }

        return canFill ? parameters : Array.Empty<SoundParameter>();
    }

    private static bool IsSameLayout(ReadOnlySpan<SoundParameter> parameters, ReadOnlySpan<SoundParameter> keyframe)
    {
        if (keyframe.Length != parameters.Length) return false;

        for (var index = 0; index < parameters.Length; index++)
        {
            if (parameters[index].Index != keyframe[index].Index) return false;
        }

        return true;
    }

    private static float Clamp(float value) => float.IsNaN(value) ? 0f : Math.Clamp(value, -MaxValue, MaxValue);

    private bool HasChangedFrom(SoundParameter keyframe) =>
        Math.Abs(Value - keyframe.Value) > ChangeTolerance * Math.Max(1f, Math.Abs(keyframe.Value));
}

internal sealed class SoundEvent
{
    private const int IdBytes = 16;

    public SoundEvent()
    {
    }

    public SoundEvent(Guid eventId, Vector3 position, SoundParameter[] parameters)
    {
        EventId = eventId;
        Position = position;
        Parameters = parameters;
    }

    public Guid EventId { get; private set; }
    public Vector3 Position { get; private set; }
    public SoundParameter[] Parameters { get; private set; } = Array.Empty<SoundParameter>();

    public void Write(ref PacketWriter packet, Vector3 origin)
    {
        Span<byte> id = stackalloc byte[IdBytes];
        EventId.TryWriteBytes(id);

        packet.WriteBytes(id);
        packet.WriteSmallVector(Position - origin);
        SoundParameter.Write(ref packet, Parameters);
    }

    public void ReadFrom(ref PacketReader packet, Vector3 origin)
    {
        EventId = new Guid(packet.ReadBytes(IdBytes));
        Position = origin + packet.ReadSmallVector();
        Parameters = SoundParameter.Read(ref packet, Parameters);
    }
}
