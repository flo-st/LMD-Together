using System.Buffers.Binary;
using LmdTogether.Core;
using UnityEngine;

namespace LmdTogether.Network;

internal readonly record struct SnapshotHeader(bool IsKeyframe, uint TrackHash, double SentAt);

[Flags]
internal enum SnapshotFlags : byte
{
    None = 0,
    Keyframe = 1,
    HasSlowParts = 2,
    Ragdolling = 4,
    NoBones = 8,
}

internal readonly record struct GroundParticles(int Total, bool HasColor, Color32 Color)
{
    public const int TotalMask = 0x7FFF;
    private const int ColorFlag = 0x8000;

    public void Write(ref PacketWriter packet)
    {
        packet.WriteUInt16((Total & TotalMask) | (HasColor ? ColorFlag : 0));
        if (!HasColor) return;

        packet.WriteByte(Color.r);
        packet.WriteByte(Color.g);
        packet.WriteByte(Color.b);
    }

    public static GroundParticles Read(ref PacketReader packet)
    {
        ushort value = packet.ReadUInt16();
        bool hasColor = (value & ColorFlag) != 0;
        Color32 color = hasColor
            ? new Color32(packet.ReadByte(), packet.ReadByte(), packet.ReadByte(), byte.MaxValue)
            : default;
        return new GroundParticles(value & TotalMask, hasColor, color);
    }
}

internal sealed class RagdollPose
{
    private const int MaxNodes = 256;

    private PackedBone[] _packedNodes = Array.Empty<PackedBone>();
    private bool[] _isMoved = Array.Empty<bool>();

    public bool IsActive { get; private set; }
    public Vector3 Position { get; private set; }
    public Quaternion Rotation { get; private set; }
    public BonePose[] Nodes { get; private set; } = Array.Empty<BonePose>();
    public byte BloodParticles { get; private set; }
    public bool[] IsMoved => _isMoved;
    public PackedBone[] PackedNodes => IsActive ? _packedNodes : Array.Empty<PackedBone>();

    public void ReadFrom(ref PacketReader packet, bool isDelta, PackedBone[]? fill)
    {
        IsActive = packet.ReadBool();
        BloodParticles = 0;
        if (!IsActive) return;

        Position = packet.ReadVector();
        Rotation = packet.ReadCompactRotation();
        BloodParticles = packet.ReadByte();
        _packedNodes = PackedBone.ReadMoved(ref packet, MaxNodes, _packedNodes, ref _isMoved, isDelta, fill);
        Nodes = BonePose.FromPacked(_packedNodes, Nodes);
    }
}

internal sealed class SnapshotKeyframe
{
    public byte Number { get; private set; }
    public uint TrackHash { get; private set; }
    public PackedBone[] Bones { get; private set; } = Array.Empty<PackedBone>();
    public SoundParameter[] SoundParameters { get; private set; } = Array.Empty<SoundParameter>();
    public List<PackedBone[]> RagdollNodes { get; } = new();

    public void Keep(RiderSnapshot snapshot)
    {
        Number = snapshot.KeyframeNumber;
        TrackHash = snapshot.TrackHash;
        Bones = CopyInto(Bones, snapshot.PackedBones);
        SoundParameters = CopyInto(SoundParameters, snapshot.SoundParameters);
        ReadOnlySpan<RagdollPose> ragdolls = snapshot.Ragdolls;

        for (var index = 0; index < ragdolls.Length; index++)
        {
            if (index == RagdollNodes.Count) RagdollNodes.Add(Array.Empty<PackedBone>());

            RagdollNodes[index] = CopyInto(RagdollNodes[index], ragdolls[index].PackedNodes);
        }
    }

    private static T[] CopyInto<T>(T[] kept, T[] source)
    {
        if (kept.Length != source.Length) kept = new T[source.Length];

        source.CopyTo(kept, 0);
        return kept;
    }
}

internal sealed class RiderSnapshot
{
    public const float TimeoutSeconds = 10f;
    private const int TrackOffset = 2;
    private const int SentAtOffset = TrackOffset + sizeof(uint);
    private const int HeaderBytes = SentAtOffset + sizeof(uint);
    private const int MaxRagdolls = 16;
    private const int MaxParticleSystems = 32;
    private const int MaxSounds = 16;

    private RagdollPose[] _ragdolls = Array.Empty<RagdollPose>();
    private int _ragdollCount;
    private SoundEvent[] _sounds = Array.Empty<SoundEvent>();
    private int _soundCount;

    public bool IsKeyframe { get; private set; }
    public bool HasSlowParts { get; private set; }
    public byte KeyframeNumber { get; private set; }
    public bool IsComplete { get; private set; }
    public uint TrackHash { get; private set; }
    public double SentAt { get; private set; }
    public Vector3 Position { get; private set; }
    public Quaternion Rotation { get; private set; }
    public PackedBone[] PackedBones { get; private set; } = Array.Empty<PackedBone>();
    public BonePose[] Bones { get; private set; } = Array.Empty<BonePose>();
    public bool IsRagdolling { get; private set; }
    public bool HasBones { get; private set; }
    public GroundParticles[] GroundParticles { get; private set; } = Array.Empty<GroundParticles>();
    public RaceProgress Race { get; private set; }
    public byte Respawns { get; private set; }
    public SoundParameter[] SoundParameters { get; private set; } = Array.Empty<SoundParameter>();
    public DronePose? Drone { get; private set; }
    public ReadOnlySpan<RagdollPose> Ragdolls => _ragdolls.AsSpan(0, _ragdollCount);
    public ReadOnlySpan<SoundEvent> Sounds => _sounds.AsSpan(0, _soundCount);

    public static SnapshotHeader PeekHeader(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < HeaderBytes) return default;

        bool isKeyframe = ((SnapshotFlags) payload[0] & SnapshotFlags.Keyframe) != 0;
        uint trackHash = BinaryPrimitives.ReadUInt32LittleEndian(payload[TrackOffset..]);
        double sentAt = BinaryPrimitives.ReadUInt32LittleEndian(payload[SentAtOffset..]) / 1000.0;
        return new SnapshotHeader(isKeyframe, trackHash, sentAt);
    }

    public void ReadFrom(ref PacketReader packet, SnapshotKeyframe? keyframe, RiderSnapshot? latest)
    {
        var flags = (SnapshotFlags) packet.ReadByte();
        IsKeyframe = (flags & SnapshotFlags.Keyframe) != 0;
        HasSlowParts = (flags & SnapshotFlags.HasSlowParts) != 0;
        IsRagdolling = (flags & SnapshotFlags.Ragdolling) != 0;
        HasBones = !IsRagdolling && (flags & SnapshotFlags.NoBones) == 0;
        KeyframeNumber = packet.ReadByte();
        TrackHash = packet.ReadUInt32();
        SentAt = packet.ReadUInt32() / 1000.0;
        Position = packet.ReadVector();
        Rotation = packet.ReadCompactRotation();

        bool hasKeyframe = keyframe is not null && keyframe.Number == KeyframeNumber &&
                           keyframe.TrackHash == TrackHash;
        SnapshotKeyframe? matching = hasKeyframe ? keyframe : null;

        if (HasBones) ReadBones(ref packet, matching?.Bones ?? latest?.PackedBones);
        else CarryBones(latest);

        if (IsRagdolling) ReadRagdolls(ref packet, matching, latest);
        else _ragdollCount = 0;

        if (HasSlowParts) ReadSlowParts(ref packet);
        else CarrySlowParts(latest);

        Respawns = packet.ReadByte();
        SoundParameter[]? soundFill = matching?.SoundParameters ?? latest?.SoundParameters;
        SoundParameters = SoundParameter.Read(ref packet, SoundParameters, soundFill);

        ReadSounds(ref packet);

        Drone = DronePose.Read(ref packet);
    }

    private void ReadBones(ref PacketReader packet, PackedBone[]? fill)
    {
        PackedBones = PackedBone.Read(
            ref packet, PackedBone.MaxBones, PackedBones, fill, !IsKeyframe, out bool isComplete);
        IsComplete = isComplete;
        Bones = BonePose.FromPacked(PackedBones, Bones);
    }

    private void CarryBones(RiderSnapshot? latest)
    {
        PackedBone[] carried = latest?.PackedBones ?? Array.Empty<PackedBone>();
        BonePose[] carriedPoses = latest?.Bones ?? Array.Empty<BonePose>();
        if (PackedBones.Length != carried.Length) PackedBones = new PackedBone[carried.Length];

        if (Bones.Length != carriedPoses.Length) Bones = new BonePose[carriedPoses.Length];

        carried.CopyTo(PackedBones, 0);
        carriedPoses.CopyTo(Bones, 0);
        IsComplete = IsRagdolling || latest is not null;
    }

    private void ReadRagdolls(ref PacketReader packet, SnapshotKeyframe? keyframe, RiderSnapshot? latest)
    {
        _ragdollCount = packet.ReadByteCount(MaxRagdolls);
        Grow(ref _ragdolls, _ragdollCount);

        for (var index = 0; index < _ragdollCount; index++)
        {
            _ragdolls[index].ReadFrom(ref packet, !IsKeyframe, FindRagdollFill(index, keyframe, latest));
        }
    }

    private static void Grow<T>(ref T[] items, int count) where T : new()
    {
        if (items.Length >= count) return;

        int known = items.Length;
        Array.Resize(ref items, count);

        for (int index = known; index < count; index++)
        {
            items[index] = new T();
        }
    }

    private static PackedBone[]? FindRagdollFill(int index, SnapshotKeyframe? keyframe, RiderSnapshot? latest)
    {
        if (keyframe is not null) return index < keyframe.RagdollNodes.Count ? keyframe.RagdollNodes[index] : null;

        return latest is not null && index < latest.Ragdolls.Length ? latest.Ragdolls[index].PackedNodes : null;
    }

    private void ReadSlowParts(ref PacketReader packet)
    {
        int count = packet.ReadByteCount(MaxParticleSystems);
        if (GroundParticles.Length != count) GroundParticles = new GroundParticles[count];

        for (var index = 0; index < count; index++)
        {
            GroundParticles[index] = Network.GroundParticles.Read(ref packet);
        }

        Race = RaceProgress.Read(ref packet);
    }

    private void CarrySlowParts(RiderSnapshot? latest)
    {
        GroundParticles[] carried = latest?.GroundParticles ?? Array.Empty<GroundParticles>();
        if (GroundParticles.Length != carried.Length) GroundParticles = new GroundParticles[carried.Length];

        carried.CopyTo(GroundParticles, 0);
        Race = latest?.Race ?? default;
    }

    private void ReadSounds(ref PacketReader packet)
    {
        _soundCount = packet.ReadByteCount(MaxSounds);
        Grow(ref _sounds, _soundCount);

        for (var index = 0; index < _soundCount; index++)
        {
            _sounds[index].ReadFrom(ref packet, Position);
        }
    }
}

internal readonly record struct DronePose(Vector3 Position, Quaternion Rotation)
{
    public static void Write(ref PacketWriter packet, DronePose? drone)
    {
        packet.WriteBool(drone.HasValue);
        if (drone is not { } pose) return;

        packet.WriteVector(pose.Position);
        packet.WriteCompactRotation(pose.Rotation);
    }

    public static DronePose? Read(ref PacketReader packet) =>
        packet.ReadBool() ? new DronePose(packet.ReadVector(), packet.ReadCompactRotation()) : null;
}

internal readonly record struct MenuPoseMessage(PackedBone[] Bones) : IPacketMessage
{
    public PacketType Type => PacketType.MenuPose;

    public void Write(ref PacketWriter packet) => PackedBone.Write(ref packet, Bones, ReadOnlySpan<PackedBone>.Empty);

    public static MenuPoseMessage Read(ref PacketReader packet, PackedBone[]? reuse = null) =>
        new(PackedBone.Read(ref packet, PackedBone.MaxBones, reuse, null, false, out _));
}
