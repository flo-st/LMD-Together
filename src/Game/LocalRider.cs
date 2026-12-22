using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMegagon.Downhill;
using Il2CppMegagon.Downhill.Cameras;
using Il2CppMegagon.Downhill.Effects;
using Il2CppMegagon.Downhill.Vehicle;
using Il2CppMegagon.Downhill.Vehicle.Controller;
using LmdTogether.Core;
using LmdTogether.Network;
using LmdTogether.Views;
using UnityEngine;

namespace LmdTogether.Game;

internal readonly record struct RunTimes(int Sections, float CompletedSeconds, float TotalSeconds, bool IsComplete);

internal sealed class LocalRider
{
    public const string ParticleRootName = "Collision_RigidBody";
    public const string TopSpineBoneName = "spine_3_BindJNT";
    public const string LightsName = "lights";

    private const string RiderMeshPath = "bike/mergedMesh";
    private const string RiderPartPrefix = "rider_";
    private const uint MaxSectionMilliseconds = 100_000_000;
    private const float KeyframeSeconds = 1f;
    private const int MaxMaskedRagdolls = 32;
    private const float SearchSeconds = 0.5f;
    private const float RagdollLookupSeconds = 0.5f;

    private static readonly string[] GroundParticlePaths =
    {
        "ParticleZero_Front/GroundParticles_Colliders/CollidingParticles",
        "ParticleZero_Front/GroundParticles_Dust/BoxDust",
        "ParticleZero_Rear/GroundParticles_Colliders/CollidingParticles",
        "ParticleZero_Rear/GroundParticles_Dust/BoxDust",
    };

    private static readonly Interval Search = new(SearchSeconds);

    private readonly PlayCamera _playCamera;
    private readonly BikeLocomotion _locomotion;
    private readonly Transform _bikeTransform;
    private readonly PoseCapture _bones;
    private readonly PackedBone[] _bonePoses;
    private readonly PackedBone[] _keyframeBones;
    private readonly GroundEmitter[] _groundEmitters;
    private readonly GroundParticles[] _groundParticles;
    private readonly Interval _ragdollLookup = new(RagdollLookupSeconds);

    private static byte _keyframeNumber;

    private RagdollRig[] _ragdolls = Array.Empty<RagdollRig>();
    private Camera? _camera;
    private float _nextKeyframeAt;
    private int _snapshotNumber;
    private bool _wasRagdolling;
    private int _activeRagdollMask;

    private LocalRider(GameObject bike, PlayCamera playCamera, BikeLocomotion locomotion, SkinnedMeshRenderer riderMesh)
    {
        Bike = bike;
        _playCamera = playCamera;
        _locomotion = locomotion;
        _bikeTransform = bike.transform;
        _bones = new PoseCapture(OrderedBones(riderMesh));
        KickPoser = new KickPoser(bike);
        _bonePoses = new PackedBone[_bones.Count];
        _keyframeBones = new PackedBone[_bones.Count];

        Transform? particleRoot = locomotion.m_collisionRigidbodyTransform;
        _groundEmitters = GroundParticlePaths
            .Select(path => particleRoot != null ? Ui.Find<ParticleSystem>(particleRoot, path) : null)
            .Select(particles => new GroundEmitter(particles))
            .ToArray();
        _groundParticles = new GroundParticles[_groundEmitters.Length];
    }

    public GameObject Bike { get; }
    public KickPoser KickPoser { get; }
    public IEnumerable<ParticleSystem?> GroundParticleSystems => _groundEmitters.Select(emitter => emitter.Particles);
    public bool IsAlive => Bike != null && _playCamera != null;
    public bool IsActive => Bike.activeInHierarchy && _playCamera.gameObject.activeInHierarchy;
    public bool IsRagdolling => _locomotion.prop_Boolean_2;
    public bool IsWritingKeyframe { get; private set; }
    public Vector3 Position => _bikeTransform.position;
    public Vector3 Right => _bikeTransform.right;
    public Vector3 Forward => _bikeTransform.forward;
    public Vector3 ListenerPosition => _playCamera.transform.position;
    public Camera? Camera => _camera != null ? _camera : _camera = _playCamera.prop_Camera_0;
    public Transform? PhysicsRoot => _locomotion.m_collisionRigidbodyTransform;

    public bool? HasLightsOn
    {
        get
        {
            if (IsRagdolling) return null;

            Transform lights = _bikeTransform.Find(LightsName);
            return lights != null ? lights.gameObject.activeSelf : null;
        }
    }

    public static int SectionCount => Safe.Read(() => RunTracker?.field_Private_Int32_1 ?? -1, -1);

    public IReadOnlyList<RagdollRig> Ragdolls
    {
        get
        {
            if (_ragdolls.Length == 0 && _ragdollLookup.HasElapsed())
            {
                _ragdolls = RagdollRig.FindFor(_locomotion, _bikeTransform);
            }

            return _ragdolls;
        }
    }

    private static ObjectPublicBoGaObInSiStObDi2LiUnique? RunTracker =>
        HighscoreManager.prop_ObjectPublicBoGaObInSiStObDi2LiUnique_0;

    public static Transform[] OrderedBones(SkinnedMeshRenderer mesh) =>
        mesh.bones.OrderBy(bone => bone != null ? bone.name : string.Empty, StringComparer.Ordinal).ToArray();

    public static SkinnedMeshRenderer? FindRiderMesh(GameObject bike)
    {
        Transform model = bike.transform.Find(RiderMeshPath);
        return model != null ? model.GetComponent<SkinnedMeshRenderer>() : null;
    }

    public static Transform? FindHead(Transform?[] bones)
    {
        foreach (Transform? bone in bones)
        {
            if (bone != null && bone.name == TopSpineBoneName) return bone;
        }

        return null;
    }

    public static GameObject[] FindRiderParts(GameObject bike, SkinnedMeshRenderer riderMesh) =>
        Enumerable.Range(0, bike.transform.childCount)
            .Select(index => bike.transform.GetChild(index).gameObject)
            .Where(child => child.name.StartsWith(RiderPartPrefix, StringComparison.Ordinal))
            .Append(riderMesh.gameObject)
            .ToArray();

    public static LocalRider? Refresh(LocalRider? current)
    {
        if (current is { IsAlive: true }) return current;

        return Search.HasElapsed() ? Find() : null;
    }

    public static bool TryReadRun(out RunTimes run)
    {
        run = default;
        ObjectPublicBoGaObInSiStObDi2LiUnique? tracker = RunTracker;
        Il2CppSystem.Collections.Generic.List<uint>? times = tracker?.field_Private_List_1_UInt32_0;
        if (tracker == null || times == null) return false;

        int sections = Math.Clamp(tracker.field_Private_Int32_0, 0, Math.Max(0, times.Count - 1));
        var completed = 0L;

        for (var index = 1; index <= sections; index++)
        {
            completed += IsSet(times[index]) ? times[index] : 0;
        }

        uint total = times.Count > 0 && IsSet(times[0]) ? times[0] : 0u;
        int allSections = tracker.field_Private_Int32_1;
        bool isComplete = allSections > 0 && tracker.field_Private_Int32_0 >= allSections;
        run = new RunTimes(sections, completed / 1000f, total / 1000f, isComplete);
        return true;
    }

    public bool TryFling(Vector3 velocityChange)
    {
        var isFlung = false;

        foreach (RagdollRig ragdoll in Ragdolls)
        {
            isFlung |= ragdoll.TryFling(velocityChange);
        }

        return isFlung;
    }

    public void Crash() => _locomotion.Method_Private_Void_CrashReason_0(CrashReason.ExternalTrigger);

    public void Spin() => BikeSpin.Start(_locomotion);

    public void WriteSnapshot(ref PacketWriter packet, RaceProgress race)
    {
        bool isRagdolling = IsRagdolling;
        int activeRagdollMask = isRagdolling ? ReadActiveRagdollMask() : 0;
        bool hasCrashEnded = _wasRagdolling && !isRagdolling;
        bool hasRagdollStarted = (activeRagdollMask & ~_activeRagdollMask) != 0;
        bool isKeyframe = Time.unscaledTime >= _nextKeyframeAt || hasCrashEnded || hasRagdollStarted;
        IsWritingKeyframe = isKeyframe;

        _wasRagdolling = isRagdolling;
        _activeRagdollMask = activeRagdollMask;

        bool isEvenSnapshot = ++_snapshotNumber % 2 == 0;
        bool hasBones = !isRagdolling && (isKeyframe || !isEvenSnapshot);
        if (hasBones) _bones.Capture(_bonePoses);

        if (isKeyframe)
        {
            _nextKeyframeAt = Time.unscaledTime + KeyframeSeconds;
            _keyframeNumber++;
            _bonePoses.CopyTo(_keyframeBones, 0);
        }

        bool hasSlowParts = isKeyframe || isEvenSnapshot;
        SnapshotFlags flags = isKeyframe ? SnapshotFlags.Keyframe : SnapshotFlags.None;
        if (hasSlowParts) flags |= SnapshotFlags.HasSlowParts;

        if (isRagdolling) flags |= SnapshotFlags.Ragdolling;
        else if (!hasBones) flags |= SnapshotFlags.NoBones;

        CaptureGroundParticles(isRagdolling);

        packet.WriteByte((byte) flags);
        packet.WriteByte(_keyframeNumber);
        packet.WriteUInt32(Level.Track?.Hash ?? 0);
        packet.WriteUInt32((uint) (Time.unscaledTimeAsDouble * 1000.0));
        packet.WriteVector(_bikeTransform.position);
        packet.WriteCompactRotation(_bikeTransform.rotation);

        ReadOnlySpan<PackedBone> keyframe = isKeyframe ? ReadOnlySpan<PackedBone>.Empty : _keyframeBones;
        if (isRagdolling) WriteRagdolls(ref packet, isKeyframe, activeRagdollMask);
        else if (hasBones) PackedBone.Write(ref packet, _bonePoses, keyframe);

        if (hasSlowParts) WriteSlowParts(ref packet, race);

        packet.WriteByte(Level.Respawns);
    }

    private void CaptureGroundParticles(bool isRagdolling)
    {
        for (var index = 0; index < _groundEmitters.Length; index++)
        {
            GroundParticles captured = _groundEmitters[index].Capture(isRagdolling);
            GroundParticles unsent = _groundParticles[index];
            _groundParticles[index] = captured.HasColor || !unsent.HasColor
                ? captured
                : captured with { HasColor = true, Color = unsent.Color };
        }
    }

    private int ReadActiveRagdollMask()
    {
        IReadOnlyList<RagdollRig> ragdolls = Ragdolls;
        var active = 0;

        for (var index = 0; index < ragdolls.Count && index < MaxMaskedRagdolls; index++)
        {
            if (ragdolls[index].IsActive) active |= 1 << index;
        }

        return active;
    }

    private void WriteRagdolls(ref PacketWriter packet, bool isKeyframe, int activeRagdollMask)
    {
        IReadOnlyList<RagdollRig> ragdolls = Ragdolls;
        packet.WriteByte((byte) ragdolls.Count);

        for (var index = 0; index < ragdolls.Count; index++)
        {
            ragdolls[index].Write(ref packet, isKeyframe, (activeRagdollMask & (1 << index)) != 0);
        }
    }

    private void WriteSlowParts(ref PacketWriter packet, RaceProgress race)
    {
        packet.WriteByte((byte) _groundParticles.Length);

        for (var index = 0; index < _groundParticles.Length; index++)
        {
            _groundParticles[index].Write(ref packet);
            _groundParticles[index] = _groundParticles[index] with { HasColor = false };
        }

        race.Write(ref packet);
    }

    private static bool IsSet(uint milliseconds) => milliseconds < MaxSectionMilliseconds;

    private static LocalRider? Find()
    {
        Il2CppReferenceArray<Transform>? players =
            Safe.Read(() => PlayerManager.prop_Il2CppReferenceArray_1_Transform_0, null);
        Transform? player = players is { Length: > 0 } ? players[0] : null;
        GameObject? bike = player != null ? player.gameObject : null;
        PlayCamera? playCamera = GameCameras.Play;
        if (bike == null || playCamera == null) return null;

        BikeLocomotion locomotion = bike.GetComponent<BikeLocomotion>();
        SkinnedMeshRenderer? riderMesh = FindRiderMesh(bike);
        return locomotion == null || riderMesh == null ? null : new LocalRider(bike, playCamera, locomotion, riderMesh);
    }

    private sealed class GroundEmitter
    {
        private readonly ParticleCounter _counter;
        private readonly VehicleGroundParticleEmitter? _wheel;
        private int _total;

        public GroundEmitter(ParticleSystem? particles)
        {
            Particles = particles;
            _counter = new ParticleCounter(particles);
            _wheel = particles != null ? FindWheelEmitter(particles.transform) : null;
        }

        public ParticleSystem? Particles { get; }

        public GroundParticles Capture(bool isRagdolling)
        {
            byte births = _counter.CountNew();
            if (isRagdolling || births == 0) return new GroundParticles(_total, false, default);

            _total = (_total + births) & GroundParticles.TotalMask;
            ObjectPublicInTeInLiTe1InGrSiVeUnique? surface = _wheel != null
                ? _wheel.field_Private_ObjectPublicInTeInLiTe1InGrSiVeUnique_0
                : null;
            Color32 color = surface != null ? surface.prop_Color_0 : Color.white;
            return new GroundParticles(_total, true, color);
        }

        private static VehicleGroundParticleEmitter? FindWheelEmitter(Transform? transform)
        {
            for (; transform != null; transform = transform.parent)
            {
                VehicleGroundParticleEmitter emitter = transform.GetComponent<VehicleGroundParticleEmitter>();
                if (emitter != null) return emitter;
            }

            return null;
        }
    }
}
