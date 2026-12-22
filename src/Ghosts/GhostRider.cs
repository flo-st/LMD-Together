using LmdTogether.Config;
using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Network;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LmdTogether.Ghosts;

internal sealed class GhostRider
{
    private const float IntervalSmoothing = 0.1f;
    private const float MinIntervalSeconds = 0.005f;
    private const float MaxIntervalSeconds = 0.5f;
    private const float JitterWeight = 2f;
    private const float BufferedIntervals = 1.5f;
    private const double ClockCatchUp = 0.05;
    private const double ClockSnapSeconds = 0.25;
    private const double MinTimestepSeconds = 0.0001;
    private const double MaxExtrapolationSeconds = 0.3;
    private const int KeptSnapshots = 3;
    private const int MaxSpareSnapshots = 8;
    private const int MaxQueuedSounds = 16;
    private const float VelocitySmoothing = 0.2f;
    private const float MaxRiderMetersPerSecond = 50f;

    private const float HeadClearance = 0.85f;
    private const float BikeClearance = 1.6f;

    private readonly GameObject _bike;
    private readonly Transform _bikeTransform;
    private readonly Transform[] _bones;
    private readonly Transform? _head;
    private readonly GameObject[] _riderParts;
    private readonly GameObject? _lights;
    private readonly GhostParticles?[] _groundParticles;
    private readonly TogetherSettings _settings;
    private readonly ClockSync _clock = new();
    private readonly List<(double Time, RiderSnapshot Snapshot)> _timeline = new();
    private readonly Stack<RiderSnapshot> _spareSnapshots = new();
    private readonly List<GhostRagdoll> _ragdolls = new();
    private readonly List<SoundEvent> _sounds = new();
    private readonly PackedBone[] _settledBones;
    private readonly bool[] _isSettled;

    private GhostDrone? _drone;
    private float _packetIntervalSeconds = 1f / 30f;
    private double _renderTime = double.NaN;
    private bool _isRiderVisible = true;
    private bool _isLampOn;
    private double _settledJumpAt = double.NaN;
    private Vector3 _lastPosition;
    private Vector3 _position;
    private Quaternion _rotation;
    private Vector3 _velocity;
    private double _lastEmittedAt = double.NegativeInfinity;

    private GhostRider(
        GameObject bike,
        Transform[] bones,
        GameObject[] riderParts,
        GhostParticles?[] groundParticles,
        TogetherSettings settings)
    {
        _bike = bike;
        _bikeTransform = bike.transform;
        _position = _bikeTransform.position;
        _rotation = _bikeTransform.rotation;
        _bones = bones;
        _settledBones = new PackedBone[bones.Length];
        _isSettled = new bool[bones.Length];
        _head = LocalRider.FindHead(bones);
        _riderParts = riderParts;
        Transform lights = bike.transform.Find(LocalRider.LightsName);
        _lights = lights != null ? lights.gameObject : null;
        _isLampOn = _lights != null && _lights.activeSelf;
        _groundParticles = groundParticles;
        _settings = settings;

        ShowCopiedRider(riderParts);
    }

    public bool IsAlive => _bike != null;
    public Transform BikeTransform => _bikeTransform;
    public Vector3 Velocity => _velocity;
    public Vector3 Position => _position;
    public Quaternion Rotation => _rotation;
    public bool IsRagdolling { get; private set; }
    public List<SoundEvent> Sounds => _sounds;

    public Vector3 TagAnchor
    {
        get
        {
            if (_isRiderVisible && _head != null) return _head.position + Vector3.up * HeadClearance;

            if (FindShownRagdoll() is { } ragdoll) return ragdoll.Head + Vector3.up * HeadClearance;

            return _position + Vector3.up * BikeClearance;
        }
    }

    public float LastReceivedAt { get; private set; }
    public RiderSnapshot? Latest => _timeline.Count > 0 ? _timeline[^1].Snapshot : null;

    public Transform? Drone => _drone?.Shown;
    public Vector3 DroneVelocity => _drone?.Velocity ?? Vector3.zero;
    public Transform? ShownRagdoll => FindShownRagdoll()?.Root;

    private double DelaySeconds =>
        BufferedIntervals * _packetIntervalSeconds + JitterWeight * _clock.AverageLatenessSeconds;

    public static GhostRider? Spawn(LocalRider template, RiderLook? look, TogetherSettings settings)
    {
        BuiltLook? built = look is { } wanted ? LookBuilder.Build(wanted) : null;

        try
        {
            return Spawn(template, built, settings);
        }
        finally
        {
            built?.Destroy();
        }
    }

    public static void ApplyBones(Transform[] bones, BonePose[] from, BonePose[] to, float blend)
    {
        int count = Math.Min(bones.Length, Math.Min(from.Length, to.Length));
        blend = Mathf.Clamp01(blend);

        for (var index = 0; index < count; index++)
        {
            ApplyBone(bones[index], from[index], to[index], blend);
        }
    }

    public static void ApplyBone(Transform bone, in BonePose from, in BonePose to, float blend)
    {
        if (from.HasPosition && to.HasPosition) bone.localPosition = Vector3.Lerp(from.Position, to.Position, blend);

        bone.localRotation = Quaternion.Slerp(from.Rotation, to.Rotation, blend);
    }

    public void AddRagdolls(LocalRider template)
    {
        if (_ragdolls.Count > 0) return;

        foreach (RagdollRig ragdoll in template.Ragdolls)
        {
            _ragdolls.Add(GhostRagdoll.CloneFrom(ragdoll.Root.gameObject));
        }
    }

    public RiderSnapshot TakeSpareSnapshot() => _spareSnapshots.Count > 0 ? _spareSnapshots.Pop() : new RiderSnapshot();

    public void KeepSpare(RiderSnapshot snapshot)
    {
        if (_spareSnapshots.Count < MaxSpareSnapshots) _spareSnapshots.Push(snapshot);
    }

    public void Push(RiderSnapshot snapshot)
    {
        double localTime = _clock.ToLocalTime(snapshot.SentAt, Time.unscaledTimeAsDouble);

        if (_timeline.Count > 0)
        {
            double previous = _timeline[^1].Time;
            localTime = Math.Max(localTime, previous + MinTimestepSeconds);
            float interval = Mathf.Clamp((float) (localTime - previous), MinIntervalSeconds, MaxIntervalSeconds);
            _packetIntervalSeconds = Mathf.Lerp(_packetIntervalSeconds, interval, IntervalSmoothing);
        }

        _timeline.Add((localTime, snapshot));

        LastReceivedAt = Time.unscaledTime;
    }

    public void Render(Camera? listener, bool? hasLightsOn)
    {
        if (_timeline.Count == 0) return;

        double renderTime = AdvanceRenderTime();
        (RiderSnapshot from, RiderSnapshot to, float blend) = FindSegment(renderTime);
        bool isJump = IsJump(from, to);
        if (isJump) blend = blend < 0.5f ? 0f : 1f;

        RiderSnapshot nearest = blend < 0.5f ? from : to;

        ApplyPose(from, to, blend);
        int bonesStart = IndexOfLastBonesAtOrBefore(renderTime);
        ApplyBoneSegment(renderTime, bonesStart, from, to, blend);
        if (isJump && blend >= 0.5f && to.SentAt != _settledJumpAt)
        {
            _settledJumpAt = to.SentAt;
            VisualCloner.SettleJiggleBones(_bike);
        }

        ApplyRagdolls(from, to, blend);
        ShowDrone(from, to, blend, listener);
        if (hasLightsOn is { } isOn) _isLampOn = isOn;

        bool hasRagdolls = _settings.ShowGhostRagdolls && _ragdolls.Count > 0;
        SetRiderVisible(!nearest.IsRagdolling || (hasRagdolls && FindShownRagdoll() is null));

        bool isLit = _isLampOn && _isRiderVisible;
        if (_lights != null && _lights.activeSelf != isLit) _lights.SetActive(isLit);

        IsRagdolling = nearest.IsRagdolling;

        EmitParticles(renderTime);
        DropSnapshotsBefore(renderTime, bonesStart);
    }

    public void Destroy()
    {
        foreach (GhostRagdoll ragdoll in _ragdolls)
        {
            ragdoll.Destroy();
        }

        foreach (GhostParticles? particles in _groundParticles)
        {
            particles?.Destroy();
        }

        _drone?.Destroy();
        VisualCloner.Destroy(_bike);
    }

    private static GhostRider? Spawn(LocalRider template, BuiltLook? built, TogetherSettings settings)
    {
        GameObject bike = VisualCloner.Clone(built?.Bike ?? template.Bike, "TogetherGhost");
        Transform physicsRoot = bike.transform.Find(LocalRider.ParticleRootName);
        if (physicsRoot != null) Object.DestroyImmediate(physicsRoot.gameObject);

        SkinnedMeshRenderer? riderMesh = LocalRider.FindRiderMesh(bike);

        if (riderMesh == null)
        {
            VisualCloner.Destroy(bike);
            Log.Warning("Ghost bike failed, rider model missing");
            return null;
        }

        var groundParticles = new List<GhostParticles?>();

        try
        {
            GameObject[] riderParts = LocalRider.FindRiderParts(bike, riderMesh);

            foreach (ParticleSystem? source in template.GroundParticleSystems)
            {
                groundParticles.Add(GhostParticles.CloneFrom(source, template.Bike.transform, bike.transform));
            }

            var ghost = new GhostRider(
                bike,
                LocalRider.OrderedBones(riderMesh),
                riderParts,
                groundParticles.ToArray(),
                settings);
            if (built?.Ragdoll != null) ghost._ragdolls.Add(GhostRagdoll.CloneFrom(built.Ragdoll));

            return ghost;
        }
        catch
        {
            foreach (GhostParticles? particles in groundParticles)
            {
                particles?.Destroy();
            }

            VisualCloner.Destroy(bike);
            throw;
        }
    }

    private void ShowDrone(RiderSnapshot from, RiderSnapshot to, float blend, Camera? listener)
    {
        if (to.Drone is not { } next)
        {
            _drone?.Hide();
            return;
        }

        _drone ??= new GhostDrone();
        _drone.Show(from.Drone ?? next, next, blend, listener, _settings);
    }

    private double AdvanceRenderTime()
    {
        double target = Time.unscaledTimeAsDouble - DelaySeconds;
        double error = target - _renderTime;
        _renderTime = double.IsNaN(_renderTime) || Math.Abs(error) > ClockSnapSeconds
            ? target
            : _renderTime + Time.unscaledDeltaTime + (error - Time.unscaledDeltaTime) * ClockCatchUp;
        return _renderTime;
    }

    private (RiderSnapshot From, RiderSnapshot To, float Blend) FindSegment(double renderTime)
    {
        int last = _timeline.Count - 1;

        if (renderTime >= _timeline[last].Time)
        {
            int previous = Math.Max(0, last - 1);
            return (
                _timeline[previous].Snapshot,
                _timeline[last].Snapshot,
                ExtrapolationBlend(previous, last, renderTime));
        }

        if (renderTime <= _timeline[0].Time)
        {
            return (_timeline[0].Snapshot, _timeline[0].Snapshot, 0f);
        }

        var next = 1;

        while (_timeline[next].Time <= renderTime)
        {
            next++;
        }

        (double fromTime, RiderSnapshot from) = _timeline[next - 1];
        (double toTime, RiderSnapshot to) = _timeline[next];
        return (from, to, (float) ((renderTime - fromTime) / (toTime - fromTime)));
    }

    private float ExtrapolationBlend(int previous, int last, double renderTime)
    {
        double span = _timeline[last].Time - _timeline[previous].Time;
        if (span <= 0.0) return 1f;

        double ahead = Math.Min(renderTime - _timeline[last].Time, MaxExtrapolationSeconds);
        return 1f + (float) (ahead / span);
    }

    private static bool IsJump(RiderSnapshot from, RiderSnapshot to)
    {
        if (from.Respawns != to.Respawns) return true;

        double seconds = Math.Max(to.SentAt - from.SentAt, MinTimestepSeconds);
        var maxMeters = (float) (MaxRiderMetersPerSecond * seconds);
        return (to.Position - from.Position).sqrMagnitude > maxMeters * maxMeters;
    }

    private void ApplyPose(RiderSnapshot from, RiderSnapshot to, float blend)
    {
        var position = Vector3.LerpUnclamped(from.Position, to.Position, blend);
        _position = position;
        _rotation = Quaternion.SlerpUnclamped(from.Rotation, to.Rotation, blend);

        _bikeTransform.SetPositionAndRotation(position, _rotation);

        float deltaTime = Time.unscaledDeltaTime;

        if (deltaTime > 0f && _lastPosition != Vector3.zero)
        {
            Vector3 moved = position - _lastPosition;
            float maxMeters = MaxRiderMetersPerSecond * deltaTime;
            bool isRidden = moved.sqrMagnitude <= maxMeters * maxMeters;
            if (isRidden) _velocity = Vector3.Lerp(_velocity, moved / deltaTime, VelocitySmoothing);
        }

        _lastPosition = position;
    }

    private void ApplyBoneSegment(double renderTime, int bonesStart, RiderSnapshot from, RiderSnapshot to, float blend)
    {
        if (from.HasBones && to.HasBones)
        {
            ApplyChangedBones(from, to, blend);
            return;
        }

        if (bonesStart < 0) return;

        int end = bonesStart + 1;

        while (end < _timeline.Count && !_timeline[end].Snapshot.HasBones)
        {
            end++;
        }

        if (end >= _timeline.Count)
        {
            ApplyChangedBones(_timeline[bonesStart].Snapshot, _timeline[bonesStart].Snapshot, 0f);
            return;
        }

        double startTime = _timeline[bonesStart].Time;
        double span = _timeline[end].Time - startTime;
        var boneBlend = (float) (span > 0.0 ? (renderTime - startTime) / span : 1.0);
        ApplyChangedBones(_timeline[bonesStart].Snapshot, _timeline[end].Snapshot, boneBlend);
    }

    private int IndexOfLastBonesAtOrBefore(double renderTime)
    {
        int found = -1;

        for (var index = 0; index < _timeline.Count && _timeline[index].Time <= renderTime; index++)
        {
            RiderSnapshot snapshot = _timeline[index].Snapshot;
            if (snapshot.HasBones) found = index;
            else if (snapshot.IsRagdolling) found = -1;
        }

        return found;
    }

    private void ApplyChangedBones(RiderSnapshot from, RiderSnapshot to, float blend)
    {
        int count = Math.Min(_bones.Length, Math.Min(from.Bones.Length, to.Bones.Length));
        blend = Mathf.Clamp01(blend);

        for (var index = 0; index < count; index++)
        {
            PackedBone start = from.PackedBones[index];
            bool isStill = start == to.PackedBones[index];
            if (isStill && _isSettled[index] && _settledBones[index] == start) continue;

            ApplyBone(_bones[index], from.Bones[index], to.Bones[index], blend);
            _settledBones[index] = start;
            _isSettled[index] = isStill;
        }
    }

    private static void ShowCopiedRider(GameObject[] riderParts)
    {
        foreach (GameObject part in riderParts)
        {
            part.SetActive(true);

            Renderer renderer = part.GetComponent<Renderer>();
            if (renderer != null) renderer.enabled = true;
        }
    }

    private void SetRiderVisible(bool isVisible)
    {
        if (_isRiderVisible == isVisible) return;

        _isRiderVisible = isVisible;

        foreach (GameObject part in _riderParts)
        {
            part.SetActive(isVisible);
            if (isVisible) VisualCloner.SettleJiggleBones(part);
        }
    }

    private GhostRagdoll? FindShownRagdoll()
    {
        foreach (GhostRagdoll ragdoll in _ragdolls)
        {
            if (ragdoll.IsShown) return ragdoll;
        }

        return null;
    }

    private void ApplyRagdolls(RiderSnapshot from, RiderSnapshot to, float blend)
    {
        bool isShown = _settings.ShowGhostRagdolls;

        for (var index = 0; index < _ragdolls.Count; index++)
        {
            _ragdolls[index].Apply(
                isShown && index < from.Ragdolls.Length ? from.Ragdolls[index] : null,
                isShown && index < to.Ragdolls.Length ? to.Ragdolls[index] : null,
                blend);
        }
    }

    private void EmitParticles(double renderTime)
    {
        foreach (GhostParticles? particles in _groundParticles)
        {
            particles?.Follow();
        }

        foreach ((double time, RiderSnapshot snapshot) in _timeline)
        {
            if (time > renderTime) break;

            if (snapshot.SentAt <= _lastEmittedAt) continue;

            _lastEmittedAt = snapshot.SentAt;
            int groundCount = Math.Min(_groundParticles.Length, snapshot.GroundParticles.Length);

            for (var index = 0; index < groundCount; index++)
            {
                _groundParticles[index]?.Emit(snapshot.GroundParticles[index], _velocity, _settings.ShowGhostParticles);
            }

            int ragdollCount = _settings.ShowGhostBlood ? Math.Min(_ragdolls.Count, snapshot.Ragdolls.Length) : 0;

            for (var index = 0; index < ragdollCount; index++)
            {
                _ragdolls[index].EmitBlood(snapshot.Ragdolls[index].BloodParticles);
            }

            ReadOnlySpan<SoundEvent> sounds = snapshot.Sounds;
            if (_sounds.Count + sounds.Length > MaxQueuedSounds) continue;

            foreach (SoundEvent sound in sounds)
            {
                _sounds.Add(sound);
            }
        }
    }

    private void DropSnapshotsBefore(double renderTime, int bonesStart)
    {
        int kept = bonesStart < 0 ? int.MaxValue : bonesStart;
        var removable = 0;

        int maximum = Math.Min(_timeline.Count - KeptSnapshots, kept);

        while (removable < maximum && _timeline[removable + 1].Time < renderTime)
        {
            removable++;
        }

        if (removable == 0) return;

        for (var index = 0; index < removable; index++)
        {
            KeepSpare(_timeline[index].Snapshot);
        }

        _timeline.RemoveRange(0, removable);
    }

    internal sealed class ClockSync
    {
        private const double WindowSeconds = 2.0;
        private const double OffsetFollow = 0.2;
        private const double LatenessFollow = 0.1;
        private const double SnapSeconds = 1.0;

        private readonly Queue<(double ReceivedAt, double Offset)> _samples = new();
        private double _offset;
        private bool _hasOffset;

        public double AverageLatenessSeconds { get; private set; }

        public double ToLocalTime(double sentAt, double receivedAt)
        {
            double observedOffset = receivedAt - sentAt;

            _samples.Enqueue((receivedAt, observedOffset));

            while (_samples.Peek().ReceivedAt < receivedAt - WindowSeconds)
            {
                _samples.Dequeue();
            }

            double fastest = double.MaxValue;

            foreach ((double ReceivedAt, double Offset) sample in _samples)
            {
                fastest = Math.Min(fastest, sample.Offset);
            }

            bool isJump = !_hasOffset || Math.Abs(fastest - _offset) > SnapSeconds;
            _offset = isJump ? fastest : _offset + (fastest - _offset) * OffsetFollow;
            _hasOffset = true;

            double lateness = Math.Max(0.0, observedOffset - _offset);
            AverageLatenessSeconds += (lateness - AverageLatenessSeconds) * LatenessFollow;
            return sentAt + _offset;
        }
    }
}
