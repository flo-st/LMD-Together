using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMegagon.Downhill.Vehicle.Controller;
using Il2CppMegagon.Framework.Character;
using LmdTogether.Network;
using UnityEngine;

namespace LmdTogether.Game;

internal sealed class RagdollRig
{
    private readonly GameObject _rootObject;
    private readonly PoseCapture _nodes;
    private readonly ParticleCounter _blood;
    private readonly Rigidbody[] _bodies;
    private readonly PackedBone[] _poses;
    private readonly PackedBone[] _startPoses;
    private readonly PackedBone[] _keyframePoses;
    private readonly bool[] _isMoved;
    private readonly bool[] _isMovedInKeyframe;

    private RagdollRig(Transform root)
    {
        Root = root;
        _rootObject = root.gameObject;
        _bodies = root.GetComponentsInChildren<Rigidbody>(true).ToArray();
        _nodes = new PoseCapture(FindNodes(root));
        _blood = new ParticleCounter(root.GetComponentsInChildren<ParticleSystem>(true).ToArray());
        _poses = new PackedBone[_nodes.Count];
        _startPoses = new PackedBone[_nodes.Count];
        _keyframePoses = new PackedBone[_nodes.Count];
        _isMoved = new bool[_nodes.Count];
        _isMovedInKeyframe = new bool[_nodes.Count];
        _nodes.Capture(_startPoses);
    }

    public Transform Root { get; }
    public bool IsActive => _rootObject.activeInHierarchy;

    public static RagdollRig[] FindFor(BikeLocomotion locomotion, Transform bike) =>
        (locomotion.field_Private_Il2CppReferenceArray_1_RagdollControll_0 ?? Enumerable.Empty<RagdollControll>())
            .Where(controller => controller != null)
            .Select(controller => FindRigRoot(controller.transform, bike))
            .DistinctBy(root => root.GetInstanceID())
            .Select(root => new RagdollRig(root))
            .ToArray();

    public static Transform[] FindNodes(Transform root) =>
        root.GetComponentsInChildren<Transform>(true).Where(node => node != root).ToArray();

    public bool TryFling(Vector3 velocityChange)
    {
        if (!IsActive) return false;

        var isFlung = false;

        foreach (Rigidbody body in _bodies)
        {
            if (body == null || body.isKinematic) continue;

            body.AddForce(velocityChange, ForceMode.VelocityChange);
            isFlung = true;
        }

        return isFlung;
    }

    public void Write(ref PacketWriter packet, bool isKeyframe, bool isActive)
    {
        byte blood = _blood.CountNew();

        packet.WriteBool(isActive);
        if (!isActive) return;

        _nodes.Capture(_poses);

        for (var index = 0; index < _poses.Length; index++)
        {
            if (!_isMoved[index]) _isMoved[index] = _poses[index].HasChangedFrom(_startPoses[index]);
        }

        packet.WriteVector(Root.position);
        packet.WriteCompactRotation(Root.rotation);
        packet.WriteByte(blood);
        ReadOnlySpan<PackedBone> keyframe = isKeyframe ? ReadOnlySpan<PackedBone>.Empty : _keyframePoses;
        PackedBone.Write(ref packet, _poses, keyframe, _isMoved, _isMovedInKeyframe);
        if (!isKeyframe) return;

        _poses.CopyTo(_keyframePoses, 0);
        _isMoved.CopyTo(_isMovedInKeyframe, 0);
    }

    private static Transform FindRigRoot(Transform controller, Transform bike)
    {
        Transform root = controller;

        while (root.parent != null && !bike.IsChildOf(root.parent))
        {
            root = root.parent;
        }

        return root;
    }
}
