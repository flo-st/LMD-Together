using Il2CppInterop.Runtime.InteropTypes.Arrays;
using LmdTogether.Config;
using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Ghosts;
using LmdTogether.Network;
using LmdTogether.Views;
using Steamworks;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace LmdTogether.Skills;

internal readonly record struct BananaMessage(uint TrackHash, ushort Id, Vector3 Position, Vector3 Direction)
    : IPacketMessage
{
    public PacketType Type => PacketType.Banana;

    public void Write(ref PacketWriter packet)
    {
        packet.WriteUInt32(TrackHash);
        packet.WriteUInt16(Id);
        packet.WriteVector(Position);
        packet.WriteSmallVector(Direction);
    }

    public static BananaMessage Read(ref PacketReader packet) => new(
        packet.ReadUInt32(),
        packet.ReadUInt16(),
        packet.ReadVector(),
        Vector3.ClampMagnitude(packet.ReadSmallVector(), 1f));
}

internal readonly record struct BananaTakenMessage(SteamId OwnerId, ushort Id) : IPacketMessage
{
    public PacketType Type => PacketType.BananaTaken;

    public void Write(ref PacketWriter packet)
    {
        packet.WriteSteamId(OwnerId);
        packet.WriteUInt16(Id);
    }

    public static BananaTakenMessage Read(ref PacketReader packet) =>
        new(packet.ReadSteamId(), packet.ReadUInt16());
}

internal sealed class Bananas
{
    private const float GroundProbeAboveMeters = 1.5f;
    private const float GroundProbeBelowMeters = 2.5f;
    private const int GroundHitCount = 8;
    private const float TouchMeters = 1.2f;
    private const float DropMeters = 2f;
    private const float ThrowHoldSeconds = 0.35f;
    private const float ThrowMeters = 20f;
    private const float ThrowSeconds = 0.6f;
    private const float ThrowArcMeters = 4f;
    private const float ThrowProbeAboveMeters = 8f;
    private const float ThrowProbeBelowMeters = 15f;
    private const float ThrowVolume = 3f;
    private const float CoreRadius = 0.035f;
    private const float CoreHeight = 0.11f;
    private const int CoreSides = 7;
    private const float InsideShare = 0.8f;
    private const float PeelThickness = 0.012f;
    private const int FlapSegments = 6;
    private const float FlapRootWidth = 0.05f;
    private const float FlapTipWidth = 0.02f;
    private const float FlapBulge = 0.03f;
    private const float FlapCurl = 0.025f;
    private const float StemAngle = 140f;
    private const float StemTilt = -15f;
    private const float StemLength = 0.06f;

    private static readonly Color PeelYellow = new(0.98f, 0.85f, 0.2f);
    private static readonly Color PeelInside = new(0.96f, 0.92f, 0.75f);
    private static readonly Color StemBrown = new(0.35f, 0.25f, 0.12f);
    private static readonly (float Angle, float Length)[] Flaps =
    {
        (0f, 0.19f), (95f, 0.16f), (185f, 0.2f), (275f, 0.15f),
    };

    private static GameObject? _template;
    private static Il2CppStructArray<RaycastHit>? _groundHits;

    private readonly Action<IPacketMessage> _send;
    private readonly List<Banana> _bananas = new();
    private readonly HashSet<SteamId> _riders = new();
    private readonly Cooldown _cooldown = new();

    private TrackIdentity? _track;
    private bool _isPressed;
    private float _pressedAt;
    private ushort _nextId;

    public Bananas(Action<IPacketMessage> send)
    {
        _send = send;
    }

    public string CooldownText => _cooldown.Text;

    public void Update(LocalRider rider, SteamId localId, bool isRiding, Dictionary<SteamId, GhostRider> ghosts)
    {
        if (!ReferenceEquals(Level.Track, _track))
        {
            Clear("track changed");
            _track = Level.Track;
        }

        ShareWithNewRiders(ghosts, localId);

        float time = Time.unscaledTime;

        for (int index = _bananas.Count - 1; index >= 0; index--)
        {
            Banana banana = _bananas[index];
            float age = time - banana.DroppedAt;

            if (isRiding && IsTouching(banana, rider, age))
            {
                Take(index, banana, rider);
                continue;
            }

            if (!banana.IsSettled) ShowFlight(banana, age);
        }

        _cooldown.Update();
    }

    public void Press(LocalRider rider)
    {
        if (rider.IsRagdolling || !_cooldown.IsReady) return;

        _isPressed = true;
        _pressedAt = Time.unscaledTime;
    }

    public void Release(LocalRider rider, SteamId localId, LobbyRules rules)
    {
        if (!_isPressed) return;

        _isPressed = false;
        if (rider.IsRagdolling) return;

        _cooldown.Start(rules.BananaCooldownSeconds);
        Drop(rider, localId, rules.BananaLimit, isThrown: Time.unscaledTime - _pressedAt >= ThrowHoldSeconds);
    }

    public void Cancel() => _isPressed = false;

    public void Receive(SteamId ownerId, BananaMessage message, int limit)
    {
        if (message.TrackHash != Level.Track?.Hash || IndexOf(ownerId, message.Id) >= 0) return;

        if (message.Direction != Vector3.zero) GameSounds.Play(GameSounds.Effort, message.Position, ThrowVolume);

        Add(ownerId, message.Id, message.Position, message.Direction, limit);
    }

    public void Receive(BananaTakenMessage message)
    {
        int index = IndexOf(message.OwnerId, message.Id);
        if (index >= 0) RemoveAt(index, isQuiet: false);
    }

    public void Clear(string reason)
    {
        _isPressed = false;
        _track = null;
        _riders.Clear();
        if (_bananas.Count == 0) return;

        Log.Info($"Removed {_bananas.Count} bananas, {reason}");

        foreach (Banana banana in _bananas)
        {
            if (banana.Body != null) Object.Destroy(banana.Body.gameObject);
        }

        _bananas.Clear();
    }

    private static GameObject BuildTemplate()
    {
        var banana = new GameObject("TogetherBanana");
        Transform root = banana.transform;
        root.SetParent(Shapes.CreateTemplate("TogetherBananaTemplate").transform, false);
        Material peel = Shapes.Solid(PeelYellow);

        Mesh core = Shapes.Cylinder(CoreRadius, CoreHeight, CoreSides);
        Shapes.AddPart(root, "Core", core, Vector3.up * (CoreHeight / 2f), peel);

        Mesh inside = Shapes.Cylinder(CoreRadius * InsideShare, PeelThickness, CoreSides);
        Shapes.AddPart(root, "Inside", inside, Vector3.up * CoreHeight, Shapes.Solid(PeelInside));

        var stemTurn = Quaternion.Euler(StemTilt, StemAngle, 0f);
        Vector3 stemAt = stemTurn * (Vector3.forward * (CoreRadius + StemLength / 2f)) + Vector3.up * PeelThickness;
        Mesh stem = Shapes.Box(new Vector3(PeelThickness * 1.5f, PeelThickness * 1.5f, StemLength));
        Shapes.AddPart(root, "Stem", stem, stemAt, Shapes.Solid(StemBrown)).localRotation = stemTurn;

        foreach ((float angle, float length) in Flaps)
        {
            Shapes.AddPart(root, "Flap", BuildFlap(length), Vector3.zero, peel).localRotation =
                Quaternion.Euler(0f, angle, 0f);
        }

        return banana;
    }

    private static Mesh BuildFlap(float length)
    {
        var path = new Vector3[FlapSegments + 1];
        var widths = new float[FlapSegments + 1];

        for (var index = 0; index <= FlapSegments; index++)
        {
            float t = index / (float) FlapSegments;
            float height = CoreHeight * (1f - t) * (1f - t) + FlapCurl * t * t * t * t + PeelThickness;
            path[index] = new Vector3(0f, height, CoreRadius + length * t);
            widths[index] = Mathf.Lerp(FlapRootWidth, FlapTipWidth, t) + FlapBulge * Mathf.Sin(t * Mathf.PI);
        }

        return Shapes.Strip(path, widths, PeelThickness);
    }

    private static Vector3 Ground(Vector3 position, float above, float below)
    {
        _groundHits ??= new Il2CppStructArray<RaycastHit>(GroundHitCount);
        int count = Physics.RaycastNonAlloc(
            position + Vector3.up * above,
            Vector3.down,
            _groundHits,
            above + below,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        Vector3 ground = position;
        float nearest = float.PositiveInfinity;

        for (var index = 0; index < count; index++)
        {
            Vector3 point = _groundHits[index].point;
            float gap = Mathf.Abs(point.y - position.y);
            if (gap >= nearest) continue;

            nearest = gap;
            ground = point;
        }

        return ground;
    }

    private static void ShowFlight(Banana banana, float age)
    {
        float flight = banana.Direction == Vector3.zero ? 1f : Mathf.Clamp01(age / ThrowSeconds);
        Vector3 behind = banana.Direction * (ThrowMeters * (1f - flight));
        Vector3 arc = Vector3.up * (ThrowArcMeters * 4f * flight * (1f - flight));

        banana.Body.position = banana.Position - behind + arc;
        banana.IsSettled = flight >= 1f;
    }

    private void Drop(LocalRider rider, SteamId localId, int limit, bool isThrown)
    {
        Vector3 forward = Kicking.Flat(rider.Forward, Vector3.forward);
        Vector3 position = rider.Position;
        Vector3 direction = isThrown ? forward : Vector3.zero;
        Vector3 at = isThrown
            ? Ground(position + forward * ThrowMeters, ThrowProbeAboveMeters, ThrowProbeBelowMeters)
            : Ground(position - forward * DropMeters, GroundProbeAboveMeters, GroundProbeBelowMeters);
        ushort id = _nextId++;

        _send(new BananaMessage(Level.Track?.Hash ?? 0, id, at, direction));
        Add(localId, id, at, direction, limit);
        if (isThrown) GameSounds.Play(GameSounds.Effort, rider.ListenerPosition, ThrowVolume);
    }

    private void Add(SteamId ownerId, ushort id, Vector3 at, Vector3 direction, int limit)
    {
        if (limit != LobbyRules.NoLimit && CountOf(ownerId) >= limit) RemoveAt(IndexOfOldest(ownerId), isQuiet: true);

        if (_template == null) _template = BuildTemplate();

        GameObject body = Object.Instantiate(_template);
        body.name = _template.name;
        body.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, Random.value * 360f, 0f));

        _bananas.Add(new Banana(body.transform, ownerId, id, at, direction, Time.unscaledTime));
    }

    private void ShareWithNewRiders(Dictionary<SteamId, GhostRider> ghosts, SteamId localId)
    {
        var hasNew = false;

        foreach (SteamId riderId in ghosts.Keys)
        {
            hasNew |= _riders.Add(riderId);
        }

        if (_riders.Count > ghosts.Count) _riders.RemoveWhere(riderId => !ghosts.ContainsKey(riderId));

        if (!hasNew || Level.Track is not { } track) return;

        var shared = 0;

        foreach (Banana banana in _bananas)
        {
            if (banana.OwnerId != localId) continue;

            _send(new BananaMessage(track.Hash, banana.Id, banana.Position, Vector3.zero));
            shared++;
        }

        if (shared > 0) Log.Info($"Sent {shared} bananas to a new rider");
    }

    private int IndexOf(SteamId ownerId, ushort id) =>
        _bananas.FindIndex(banana => banana.OwnerId == ownerId && banana.Id == id);

    private int CountOf(SteamId ownerId)
    {
        var count = 0;

        foreach (Banana banana in _bananas)
        {
            if (banana.OwnerId == ownerId) count++;
        }

        return count;
    }

    private int IndexOfOldest(SteamId ownerId) => _bananas.FindIndex(banana => banana.OwnerId == ownerId);

    private static bool IsTouching(Banana banana, LocalRider rider, float age)
    {
        bool isFlying = banana.Direction != Vector3.zero && age < ThrowSeconds;
        bool isFar = (rider.Position - banana.Position).sqrMagnitude > TouchMeters * TouchMeters;
        if (isFlying || isFar) return false;

        return !rider.IsRagdolling && !BikeSpin.IsSpinning;
    }

    private void Take(int index, Banana banana, LocalRider rider)
    {
        _send(new BananaTakenMessage(banana.OwnerId, banana.Id));
        RemoveAt(index, isQuiet: false);

        rider.Spin();
        Notifications.Show("You slipped on a banana");
    }

    private void RemoveAt(int index, bool isQuiet)
    {
        Banana banana = _bananas[index];
        if (!isQuiet) GameSounds.Play(GameSounds.Hit, banana.Position);

        if (banana.Body != null) Object.Destroy(banana.Body.gameObject);

        _bananas.RemoveAt(index);
    }

    private sealed record Banana(
        Transform Body,
        SteamId OwnerId,
        ushort Id,
        Vector3 Position,
        Vector3 Direction,
        float DroppedAt)
    {
        public bool IsSettled { get; set; }
    }
}
