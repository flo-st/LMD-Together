using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Network;
using UnityEngine;

namespace LmdTogether.Ghosts;

internal sealed class GhostRagdoll
{
    private readonly GameObject _root;
    private readonly Transform[] _nodes;
    private readonly GhostParticles? _blood;
    private readonly Transform? _head;

    private GhostRagdoll(GameObject root)
    {
        _root = root;
        _nodes = RagdollRig.FindNodes(root.transform);
        _head = LocalRider.FindHead(_nodes);

        ParticleSystem bloodParticles = root.GetComponentInChildren<ParticleSystem>(true);
        _blood = bloodParticles != null ? GhostParticles.Use(bloodParticles) : null;
    }

    public bool IsShown => _root != null && _root.activeSelf;
    public Transform Root => _root.transform;
    public Vector3 Head => _head != null ? _head.position : _root.transform.position;

    public static GhostRagdoll CloneFrom(GameObject template)
    {
        GameObject root = VisualCloner.Clone(template, "TogetherGhostRagdoll");
        root.SetActive(false);
        return new GhostRagdoll(root);
    }

    public void Apply(RagdollPose? from, RagdollPose? to, float blend)
    {
        RagdollPose? nearest = blend < 0.5f ? from : to;
        if (from is null || to is null || nearest is not { IsActive: true })
        {
            if (_root.activeSelf) _root.SetActive(false);
            return;
        }

        RagdollPose start = from.IsActive ? from : to;
        RagdollPose end = to.IsActive ? to : from;
        Transform root = _root.transform;
        root.SetPositionAndRotation(
            Vector3.LerpUnclamped(start.Position, end.Position, blend),
            Quaternion.SlerpUnclamped(start.Rotation, end.Rotation, blend));

        ApplyMovedNodes(start, end, blend);
        if (_root.activeSelf) return;

        _root.SetActive(true);
        VisualCloner.SettleJiggleBones(_root);
    }

    public void EmitBlood(int count) => _blood?.Emit(count);

    public void Destroy()
    {
        VisualCloner.Destroy(_root);
    }

    private void ApplyMovedNodes(RagdollPose start, RagdollPose end, float blend)
    {
        int count = Math.Min(_nodes.Length, Math.Min(start.Nodes.Length, end.Nodes.Length));
        blend = Mathf.Clamp01(blend);

        for (var index = 0; index < count; index++)
        {
            if (!end.IsMoved[index]) continue;

            BonePose from = start.IsMoved[index] ? start.Nodes[index] : end.Nodes[index];
            GhostRider.ApplyBone(_nodes[index], from, end.Nodes[index], blend);
        }
    }
}
