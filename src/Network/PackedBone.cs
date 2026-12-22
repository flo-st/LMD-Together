using UnityEngine;

namespace LmdTogether.Network;

internal readonly record struct PackedBone(uint Rotation, Half X, Half Y, Half Z, bool HasPosition)
{
    public const int MaxBones = 512;
    private const float MinRotationDot = 0.99999048f;
    private const float MaxPositionDrift = 0.001f;

    public static PackedBone Pack(Vector3 position, Quaternion rotation, bool hasPosition) => new(
        CompactRotation.Pack(rotation.x, rotation.y, rotation.z, rotation.w),
        (Half) position.x,
        (Half) position.y,
        (Half) position.z,
        hasPosition);

    public static void Write(
        ref PacketWriter packet,
        ReadOnlySpan<PackedBone> bones,
        scoped ReadOnlySpan<PackedBone> keyframe,
        scoped ReadOnlySpan<bool> isMoved = default,
        scoped ReadOnlySpan<bool> isMovedInKeyframe = default)
    {
        bool hasMovedMask = isMoved.Length > 0;
        bool isDelta = keyframe.Length > 0;

        Span<bool> isIncluded = stackalloc bool[bones.Length];
        Span<bool> hasPosition = stackalloc bool[bones.Length];

        for (var index = 0; index < bones.Length; index++)
        {
            bool isBoneMoved = !hasMovedMask || isMoved[index];
            bool wasInKeyframe = !hasMovedMask || isMovedInKeyframe[index];
            bool isKnown = isDelta && wasInKeyframe && !bones[index].HasChangedFrom(keyframe[index]);
            isIncluded[index] = isBoneMoved && !isKnown;
            hasPosition[index] = isIncluded[index] && bones[index].HasPosition;
        }

        packet.WriteUInt16(bones.Length);
        if (hasMovedMask) packet.WriteBits(isMoved);

        if (isDelta) packet.WriteBits(isIncluded);

        WriteIncluded(ref packet, bones, isIncluded, hasPosition);
    }

    public static PackedBone[] Read(
        ref PacketReader packet,
        int maximum,
        PackedBone[]? reuse,
        PackedBone[]? fill,
        bool isDelta,
        out bool isComplete)
    {
        bool[] noMovedMask = Array.Empty<bool>();
        return ReadBones(
            ref packet, maximum, reuse, fill, isDelta, hasMovedMask: false, ref noMovedMask, out isComplete);
    }

    public static PackedBone[] ReadMoved(
        ref PacketReader packet,
        int maximum,
        PackedBone[] reuse,
        ref bool[] isMoved,
        bool isDelta,
        PackedBone[]? fill) =>
        ReadBones(ref packet, maximum, reuse, fill, isDelta, hasMovedMask: true, ref isMoved, out _);

    public bool HasChangedFrom(PackedBone keyframe)
    {
        if (HasPosition != keyframe.HasPosition) return true;

        if (HasPosition && IsMoved(X, keyframe.X, Y, keyframe.Y, Z, keyframe.Z)) return true;

        if (Rotation == keyframe.Rotation) return false;

        (float x, float y, float z, float w) = CompactRotation.Unpack(Rotation);
        (float keyX, float keyY, float keyZ, float keyW) = CompactRotation.Unpack(keyframe.Rotation);
        float dot = Math.Abs(x * keyX + y * keyY + z * keyZ + w * keyW);
        return dot < MinRotationDot;
    }

    public BonePose ToPose()
    {
        (float x, float y, float z, float w) = CompactRotation.Unpack(Rotation);
        Vector3 position = HasPosition ? new Vector3((float) X, (float) Y, (float) Z) : Vector3.zero;
        return new BonePose(position, new Quaternion(x, y, z, w), HasPosition);
    }

    private static bool IsMoved(Half x, Half keyX, Half y, Half keyY, Half z, Half keyZ) =>
        Math.Abs((float) x - (float) keyX) > MaxPositionDrift ||
        Math.Abs((float) y - (float) keyY) > MaxPositionDrift ||
        Math.Abs((float) z - (float) keyZ) > MaxPositionDrift;

    private static PackedBone[] ReadBones(
        ref PacketReader packet,
        int maximum,
        PackedBone[]? reuse,
        PackedBone[]? fill,
        bool isDelta,
        bool hasMovedMask,
        ref bool[] isMoved,
        out bool isComplete)
    {
        int count = packet.ReadCount(maximum);
        PackedBone[] bones = reuse is not null && reuse.Length == count ? reuse : new PackedBone[count];
        Span<bool> isIncluded = stackalloc bool[count];
        Span<bool> hasPosition = stackalloc bool[count];

        if (hasMovedMask)
        {
            if (isMoved.Length != count) isMoved = new bool[count];

            packet.ReadBits(isMoved);
        }

        if (isDelta) packet.ReadBits(isIncluded);
        else if (hasMovedMask) isMoved.CopyTo(isIncluded);
        else isIncluded.Fill(true);

        packet.ReadBits(hasPosition);
        bool canFill = fill is not null && fill.Length == count;
        isComplete = true;

        for (var index = 0; index < count; index++)
        {
            bool isBoneMoved = !hasMovedMask || isMoved[index];

            if (isIncluded[index])
            {
                bones[index] = ReadBone(ref packet, hasPosition[index]);
            }
            else if (isBoneMoved && canFill)
            {
                bones[index] = fill![index];
            }
            else if (hasMovedMask)
            {
                isMoved[index] = false;
            }
            else
            {
                bones[index] = default;
                isComplete = false;
            }
        }

        return bones;
    }

    private static void WriteIncluded(
        ref PacketWriter packet,
        ReadOnlySpan<PackedBone> bones,
        scoped ReadOnlySpan<bool> isIncluded,
        scoped ReadOnlySpan<bool> hasPosition)
    {
        packet.WriteBits(hasPosition);

        for (var index = 0; index < bones.Length; index++)
        {
            if (!isIncluded[index]) continue;

            PackedBone bone = bones[index];

            if (bone.HasPosition)
            {
                packet.WriteHalf((float) bone.X);
                packet.WriteHalf((float) bone.Y);
                packet.WriteHalf((float) bone.Z);
            }

            packet.WriteUInt32(bone.Rotation);
        }
    }

    private static PackedBone ReadBone(ref PacketReader packet, bool hasPosition)
    {
        if (!hasPosition) return new PackedBone(packet.ReadUInt32(), default, default, default, false);

        var x = (Half) packet.ReadHalf();
        var y = (Half) packet.ReadHalf();
        var z = (Half) packet.ReadHalf();
        return new PackedBone(packet.ReadUInt32(), x, y, z, true);
    }
}

internal readonly record struct BonePose(Vector3 Position, Quaternion Rotation, bool HasPosition)
{
    public static BonePose[] FromPacked(PackedBone[] packed, BonePose[]? reuse)
    {
        BonePose[] poses = reuse is not null && reuse.Length == packed.Length ? reuse : new BonePose[packed.Length];

        for (var index = 0; index < packed.Length; index++)
        {
            poses[index] = packed[index].ToPose();
        }

        return poses;
    }
}
