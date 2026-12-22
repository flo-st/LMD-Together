using UnityEngine;
using UnityEngine.Animations;

namespace LmdTogether.Game;

internal sealed class KickPoser
{
    private const float LeanDegrees = 18f;
    private const float DuckDegrees = 10f;

    private readonly Transform _bike;
    private readonly Skeleton[] _skeletons;

    public KickPoser(GameObject bike)
    {
        _bike = bike.transform;
        _skeletons = Skeleton.FindAll(bike);
    }

    public void Apply(bool isToTheRight, float progress)
    {
        if (progress is < 0f or >= 1f) return;

        var pose = Pose.At(progress);
        float side = isToTheRight ? 1f : -1f;

        foreach (Skeleton skeleton in _skeletons)
        {
            Transform? top = skeleton.UpperSpine[^1];
            Vector3 topPosition = top != null ? top.position : Vector3.zero;
            Quaternion topRotation = top != null ? top.rotation : Quaternion.identity;

            LeanAway(skeleton.UpperSpine, side, pose.Lean);
            if (top != null) MoveRigs(skeleton.Rigs, top, topPosition, topRotation);

            Leg leg = isToTheRight ? skeleton.Right : skeleton.Left;
            if (!leg.IsComplete) continue;

            Aim(leg.Hip!, leg.Knee!, ToWorld(pose.Thigh, side), pose.Weight);
            Aim(leg.Knee!, leg.Ankle!, ToWorld(pose.Shin, side), pose.Weight);
        }
    }

    private static void MoveRigs(Transform[] rigs, Transform top, Vector3 oldPosition, Quaternion oldRotation)
    {
        Quaternion turn = top.rotation * Quaternion.Inverse(oldRotation);

        foreach (Transform rig in rigs)
        {
            if (rig == null) continue;

            rig.position = top.position + turn * (rig.position - oldPosition);
            rig.rotation = turn * rig.rotation;
        }
    }

    private void LeanAway(Transform?[] upperSpine, float side, float lean)
    {
        if (lean <= 0f) return;

        float perBone = lean * Mathf.Deg2Rad / upperSpine.Length;
        Vector3 up = _bike.up;
        Vector3 tilted = up * Mathf.Cos(perBone * LeanDegrees) -
                         _bike.right * (side * Mathf.Sin(perBone * LeanDegrees)) +
                         _bike.forward * Mathf.Sin(perBone * DuckDegrees);
        var turn = Quaternion.FromToRotation(up, tilted);

        foreach (Transform? bone in upperSpine)
        {
            if (bone != null) bone.rotation = turn * bone.rotation;
        }
    }

    private static void Aim(Transform joint, Transform end, Vector3 direction, float weight)
    {
        Vector3 current = end.position - joint.position;
        var wanted = Vector3.Slerp(current.normalized, direction, weight);
        joint.rotation = Quaternion.FromToRotation(current, wanted) * joint.rotation;
    }

    private Vector3 ToWorld(Vector3 kickDirection, float side) =>
        _bike.TransformDirection(kickDirection.x * side, kickDirection.y, kickDirection.z).normalized;

    private static Transform? Bone(SkinnedMeshRenderer mesh, string name) =>
        mesh.bones.FirstOrDefault(bone => bone != null && bone.name == name);

    private readonly record struct Leg(Transform? Hip, Transform? Knee, Transform? Ankle)
    {
        public bool IsComplete => Hip != null && Knee != null && Ankle != null;

        public static Leg Find(SkinnedMeshRenderer mesh, string side) => new(
            Bone(mesh, $"hip_{side}_BindJNT"),
            Bone(mesh, $"knee_{side}_BindJNT"),
            Bone(mesh, $"ankle_{side}_BindJNT"));
    }

    private readonly record struct Skeleton(Leg Left, Leg Right, Transform?[] UpperSpine, Transform[] Rigs)
    {
        public static Skeleton[] FindAll(GameObject bike)
        {
            var skeletons = new List<Skeleton>();
            ParentConstraint[] constraints = bike.GetComponentsInChildren<ParentConstraint>(true);

            foreach (SkinnedMeshRenderer mesh in bike.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Transform?[] spine = { Bone(mesh, "spine_2_BindJNT"), Bone(mesh, LocalRider.TopSpineBoneName) };
                if (spine[0] == null || skeletons.Any(known => known.UpperSpine[0] == spine[0])) continue;

                Transform[] rigs = spine[1] is { } top ? FindRigs(constraints, top) : Array.Empty<Transform>();
                skeletons.Add(new Skeleton(Leg.Find(mesh, "L"), Leg.Find(mesh, "R"), spine, rigs));
            }

            return skeletons.ToArray();
        }

        private static Transform[] FindRigs(ParentConstraint[] constraints, Transform top) => constraints
            .Where(constraint => Follows(constraint, top))
            .Select(constraint => constraint.transform)
            .ToArray();

        private static bool Follows(ParentConstraint constraint, Transform top)
        {
            for (var index = 0; index < constraint.sourceCount; index++)
            {
                Transform source = constraint.GetSource(index).sourceTransform;
                if (source != null && source.IsChildOf(top)) return true;
            }

            return false;
        }
    }

    private readonly record struct Pose(Vector3 Thigh, Vector3 Shin, float Weight, float Lean)
    {
        private const float LiftEnd = 0.15f;
        private const float SnapEnd = 0.32f;
        private const float HoldEnd = 0.48f;
        private const float PullEnd = 0.75f;
        private const float LiftedLean = 0.35f;

        private static readonly Vector3 LiftThigh = new(0.55f, -0.45f, 0.3f);
        private static readonly Vector3 LiftShin = new(0.35f, -0.9f, 0.05f);
        private static readonly Vector3 ExtendThigh = new(0.92f, -0.32f, 0.08f);
        private static readonly Vector3 ExtendShin = new(0.92f, -0.36f, 0.04f);

        public static Pose At(float progress) => progress switch
        {
            < LiftEnd => Lifted(Smooth(progress / LiftEnd)),
            < SnapEnd => Between(EaseOut((progress - LiftEnd) / (SnapEnd - LiftEnd))),
            < HoldEnd => Between(1f),
            < PullEnd => Between(1f - Smooth((progress - HoldEnd) / (PullEnd - HoldEnd))),
            _ => Lifted(1f - Smooth((progress - PullEnd) / (1f - PullEnd))),
        };

        private static Pose Lifted(float weight) => new(LiftThigh, LiftShin, weight, LiftedLean * weight);

        private static Pose Between(float extended) => new(
            Vector3.Lerp(LiftThigh, ExtendThigh, extended),
            Vector3.Lerp(LiftShin, ExtendShin, extended),
            1f,
            Mathf.Lerp(LiftedLean, 1f, extended));

        private static float Smooth(float t) => Mathf.SmoothStep(0f, 1f, t);

        private static float EaseOut(float t) => 1f - Mathf.Pow(1f - Mathf.Clamp01(t), 3f);
    }
}
