using LmdTogether.Network;
using UnityEngine;

namespace LmdTogether.Game;

internal sealed class PoseCapture
{
    private const float Tolerance = 0.0001f;

    private readonly Transform[] _transforms;
    private readonly Vector3[] _start;
    private readonly bool[] _hasMoved;

    public PoseCapture(Transform[] transforms)
    {
        _transforms = transforms;
        _start = transforms.Select(transform => transform != null ? transform.localPosition : Vector3.zero).ToArray();
        _hasMoved = new bool[transforms.Length];
    }

    public int Count => _transforms.Length;

    public void Capture(PackedBone[] bones)
    {
        for (var index = 0; index < bones.Length; index++)
        {
            Transform transform = _transforms[index];

            if (transform == null)
            {
                bones[index] = PackedBone.Pack(Vector3.zero, Quaternion.identity, false);
                continue;
            }

            Vector3 position = transform.localPosition;
            _hasMoved[index] |= (position - _start[index]).sqrMagnitude > Tolerance * Tolerance;
            bones[index] = PackedBone.Pack(position, transform.localRotation, _hasMoved[index]);
        }
    }
}
