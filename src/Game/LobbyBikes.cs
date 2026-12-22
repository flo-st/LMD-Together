using LmdTogether.Core;
using LmdTogether.Ghosts;
using LmdTogether.Network;
using Steamworks;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace LmdTogether.Game;

internal sealed class LobbyBikes
{
    private const string MenuBikeName = "Bike(Clone)";
    private const int SpotCount = 7;
    private const float SpotMeters = 3f;
    private const float FirstSpotDegrees = 135f;
    private const float SpotStepDegrees = 30f;
    private const float MaxTurnDegrees = 25f;
    private const float PoseSendSeconds = 0.1f;
    private const float PoseResendSeconds = 1f;
    private const float PlaybackDelaySeconds = 0.25f;
    private const float PoseKeptSeconds = 2f;
    private const float RefindSeconds = 0.5f;
    private const float CampCheckSeconds = 0.25f;
    private const float MovedMeters = 0.3f;
    private const float SettleSeconds = 0.4f;
    private const float StillMeters = 0.01f;

    private readonly List<Bike> _bikes = new();
    private readonly List<Bike> _leaving = new();
    private readonly Dictionary<SteamId, List<PoseSample>> _poses = new();
    private readonly Interval _poseSend = new(PoseSendSeconds);
    private readonly Interval _campCheck = new(CampCheckSeconds);
    private readonly Random _random = new();

    private Transform[] _menuBones = Array.Empty<Transform>();
    private PoseCapture? _capture;
    private PackedBone[] _capturedBones = Array.Empty<PackedBone>();
    private PackedBone[] _sentBones = Array.Empty<PackedBone>();
    private PackedBone[] _receivedBones = Array.Empty<PackedBone>();
    private float _poseResendAt;
    private Transform? _menuBike;
    private Camera? _menuCamera;
    private Vector3 _arrangedAt;
    private string _arrangedCamp = string.Empty;
    private string _camp = string.Empty;
    private string _campMountain = string.Empty;
    private int _campTime = -1;
    private float _refindAt;
    private float _stillSince;
    private Vector3 _lastPosition;
    private Vector3 _lastCamera;

    private bool HasCamp => _campMountain.Length > 0;
    private Camera? MenuCamera => _menuCamera != null ? _menuCamera : _menuCamera = GameCameras.Menu;

    public void Update(Dictionary<SteamId, RiderLook> looks, bool isShown)
    {
        if (!isShown)
        {
            if (_bikes.Count > 0 || _leaving.Count > 0) Clear();
            return;
        }

        if (_campCheck.HasElapsed()) ReadCamp();

        if (!HasMenuBike())
        {
            SetShown(false);
            if (Time.unscaledTime < _refindAt) return;

            _refindAt = Time.unscaledTime + RefindSeconds;
            if (!HasCamp || !TryFindMenuBike()) return;

            Arrange();
        }

        SetShown(true);
        Sync(looks);
        if (_bikes.Count == 0 && _leaving.Count == 0) return;

        FollowCamp();
        Animate();
    }

    public void SendPose(RiderConnection session)
    {
        if (_capture == null || !HasMenuBike() || !_poseSend.HasElapsed()) return;

        _capture.Capture(_capturedBones);

        bool isResend = Time.unscaledTime >= _poseResendAt;
        if (!isResend && !HasChanged(_capturedBones, _sentBones)) return;

        _capturedBones.CopyTo(_sentBones, 0);
        _poseResendAt = Time.unscaledTime + PoseResendSeconds;
        session.SendFromRider(new MenuPoseMessage(_sentBones));
    }

    public void ReceivePose(SteamId riderId, PacketReader packet)
    {
        _receivedBones = MenuPoseMessage.Read(ref packet, _receivedBones).Bones;

        if (!_poses.TryGetValue(riderId, out List<PoseSample>? poses))
        {
            _poses[riderId] = poses = new List<PoseSample>();
        }

        float now = Time.unscaledTime;
        BonePose[]? reuse = null;

        while (poses.Count > 0 && poses[0].Time < now - PoseKeptSeconds)
        {
            reuse = poses[0].Bones;
            poses.RemoveAt(0);
        }

        poses.Add(new PoseSample(now, BonePose.FromPacked(_receivedBones, reuse)));
    }

    public void Clear()
    {
        Destroy(_bikes);
        Destroy(_leaving);

        _poses.Clear();

        _menuBones = Array.Empty<Transform>();
        _capture = null;
        _menuBike = null;
    }

    private bool HasMenuBike() =>
        _menuBike != null && _menuBike.gameObject.activeInHierarchy && _menuBones.Length > 0 && _menuBones[0] != null;

    private void Sync(Dictionary<SteamId, RiderLook> looks)
    {
        for (int index = _bikes.Count - 1; index >= 0; index--)
        {
            Bike bike = _bikes[index];
            if (looks.TryGetValue(bike.RiderId, out RiderLook look) && look == bike.Look && bike.Root != null) continue;

            VisualCloner.Destroy(bike.Root);

            _bikes.RemoveAt(index);
            if (!looks.ContainsKey(bike.RiderId)) _poses.Remove(bike.RiderId);
        }

        foreach ((SteamId riderId, RiderLook look) in looks)
        {
            if (_bikes.Count >= SpotCount) return;

            if (FindBike(riderId) >= 0) continue;

            if (Build(riderId, look, FreeSlot(), RandomTurn()) is not { } added) continue;

            _bikes.Add(added);
            Place(added);
        }
    }

    private int FindBike(SteamId riderId)
    {
        for (var index = 0; index < _bikes.Count; index++)
        {
            if (_bikes[index].RiderId == riderId) return index;
        }

        return -1;
    }

    private int FreeSlot()
    {
        for (var slot = 0; slot < SpotCount; slot++)
        {
            if (!_bikes.Exists(bike => bike.Slot == slot)) return slot;
        }

        return SpotCount - 1;
    }

    private float RandomTurn() => (float) (_random.NextDouble() * 2.0 - 1.0) * MaxTurnDegrees;

    private static Bike? Build(SteamId riderId, RiderLook look, int slot, float turn)
    {
        if (LookBuilder.Build(look) is not { } built) return null;

        GameObject root = VisualCloner.Clone(built.Bike, "TogetherLobbyBike");

        built.Destroy();

        Transform physicsRoot = root.transform.Find(LocalRider.ParticleRootName);
        if (physicsRoot != null) Object.DestroyImmediate(physicsRoot.gameObject);

        return new Bike(riderId, look, slot, turn, root, FindBones(root));
    }

    private static Transform[] FindBones(GameObject root) =>
        LocalRider.FindRiderMesh(root) is { } mesh ? LocalRider.OrderedBones(mesh) : Array.Empty<Transform>();

    private void FollowCamp()
    {
        if (_menuBike == null) return;

        Vector3 position = _menuBike.position;
        bool hasSwitched = _camp != _arrangedCamp && HasCamp;

        if (hasSwitched && _leaving.Count == 0) CopyToLeaving();

        if (hasSwitched || Vector3.Distance(position, _arrangedAt) > MovedMeters) Arrange();

        Camera? menuCamera = MenuCamera;
        Vector3 camera = menuCamera != null ? menuCamera.transform.position : _lastCamera;
        bool isMoving = Vector3.Distance(position, _lastPosition) > StillMeters ||
                        Vector3.Distance(camera, _lastCamera) > StillMeters;
        if (isMoving) _stillSince = Time.unscaledTime;

        _lastPosition = position;
        _lastCamera = camera;
        if (Time.unscaledTime - _stillSince < SettleSeconds) return;

        Destroy(_leaving);
    }

    private void CopyToLeaving()
    {
        for (var index = 0; index < _bikes.Count; index++)
        {
            Bike bike = _bikes[index];
            GameObject copy = VisualCloner.Copy(bike.Root);

            _leaving.Add(bike);

            _bikes[index] = bike with { Root = copy, Bones = FindBones(copy) };
        }
    }

    private void Animate()
    {
        float time = Time.unscaledTime - PlaybackDelaySeconds;
        Animate(_bikes, time);
        Animate(_leaving, time);
    }

    private void Animate(List<Bike> bikes, float time)
    {
        foreach (Bike bike in bikes)
        {
            if (bike.Root == null || !_poses.TryGetValue(bike.RiderId, out List<PoseSample>? poses) || poses.Count == 0)
            {
                continue;
            }

            var next = 0;

            while (next < poses.Count - 1 && poses[next].Time <= time)
            {
                next++;
            }

            PoseSample to = poses[next];
            PoseSample from = next > 0 ? poses[next - 1] : to;
            float span = to.Time - from.Time;
            float blend = span > 0f ? (time - from.Time) / span : 1f;

            GhostRider.ApplyBones(bike.Bones, from.Bones, to.Bones, blend);
        }
    }

    private void ReadCamp()
    {
        (string mountainId, int timeOfDay) = MenuNavigator.ReadCamp();
        if (mountainId == _campMountain && timeOfDay == _campTime) return;

        _campMountain = mountainId;
        _campTime = timeOfDay;
        _camp = $"{mountainId}/{timeOfDay}";
    }

    private bool TryFindMenuBike()
    {
        var menuBike = GameObject.Find(MenuBikeName);
        if (menuBike == null || MenuCamera == null || !menuBike.activeInHierarchy) return false;

        SkinnedMeshRenderer? menuMesh = LocalRider.FindRiderMesh(menuBike);
        if (menuMesh == null) return false;

        _menuBike = menuBike.transform;
        _menuBones = LocalRider.OrderedBones(menuMesh);
        _capture = new PoseCapture(_menuBones);
        _capturedBones = new PackedBone[_capture.Count];
        _sentBones = new PackedBone[_capture.Count];
        _poseResendAt = 0f;
        return true;
    }

    private static bool HasChanged(PackedBone[] bones, PackedBone[] sent)
    {
        for (var index = 0; index < bones.Length; index++)
        {
            if (bones[index].HasChangedFrom(sent[index])) return true;
        }

        return false;
    }

    private void Arrange()
    {
        if (_menuBike == null) return;

        _arrangedAt = _menuBike.position;
        _arrangedCamp = _camp;

        foreach (Bike bike in _bikes)
        {
            Place(bike);
        }
    }

    private void Place(Bike bike)
    {
        if (_menuBike == null || bike.Root == null) return;

        int side = (bike.Slot + 1) / 2 * (bike.Slot % 2 == 1 ? -1 : 1);
        float degrees = FirstSpotDegrees + side * SpotStepDegrees;
        Vector3 offset = Quaternion.Euler(0f, degrees, 0f) * Vector3.forward * SpotMeters;
        var rotation = Quaternion.Euler(0f, _menuBike.eulerAngles.y + degrees + 180f + bike.Turn, 0f);

        bike.Root.transform.SetPositionAndRotation(_menuBike.TransformPoint(offset), rotation);
    }

    private void SetShown(bool isShown)
    {
        foreach (Bike bike in _bikes)
        {
            if (bike.Root != null && bike.Root.activeSelf != isShown) bike.Root.SetActive(isShown);
        }
    }

    private static void Destroy(List<Bike> bikes)
    {
        foreach (Bike bike in bikes)
        {
            VisualCloner.Destroy(bike.Root);
        }

        bikes.Clear();
    }

    private sealed record Bike(
        SteamId RiderId,
        RiderLook Look,
        int Slot,
        float Turn,
        GameObject Root,
        Transform[] Bones);

    private readonly record struct PoseSample(float Time, BonePose[] Bones);
}
