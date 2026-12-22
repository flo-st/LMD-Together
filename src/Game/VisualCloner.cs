using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMegagon.Framework.Graphics;
using UnityEngine;
using CosmeticConstraint = Il2CppMegagon.Framework.Constraints.ParentConstraint;
using Object = UnityEngine.Object;

namespace LmdTogether.Game;

internal static class VisualCloner
{
    private static readonly HashSet<IntPtr> OwnedMeshes = new();

    public static GameObject Clone(GameObject template, string name)
    {
        GameObject clone = InstantiateAtRest(template, created =>
        {
            created.name = name;
            OwnColoredMeshes(created);
            RemoveGameplayComponents(created);
            OwnMaterials(created);
        });

        foreach (ParticleSystem particles in clone.GetComponentsInChildren<ParticleSystem>(true))
        {
            Silence(particles);
        }

        return clone;
    }

    public static GameObject Copy(GameObject clone) =>
        InstantiateAtRest(clone, created =>
        {
            OwnMaterials(created);
            CopyOwnedMeshes(created);
        });

    public static void Destroy(GameObject? clone)
    {
        if (clone == null) return;

        FreeOwnedMeshes(clone);

        foreach (Renderer renderer in clone.GetComponentsInChildren<Renderer>(true))
        {
            foreach (Material material in renderer.sharedMaterials)
            {
                if (material != null) Object.Destroy(material);
            }
        }

        Object.Destroy(clone);
    }

    public static void SettleJiggleBones(GameObject root)
    {
        foreach (SoxAtkJiggleBone bone in root.GetComponentsInChildren<SoxAtkJiggleBone>())
        {
            bone.ResetPosition();
        }
    }

    public static void Silence(ParticleSystem particles)
    {
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
    }

    private static GameObject InstantiateAtRest(GameObject template, Action<GameObject> prepare)
    {
        var holder = new GameObject("TogetherCloneHolder");
        holder.SetActive(false);

        GameObject created = Object.Instantiate(template, holder.transform);
        prepare(created);
        PoseJiggleBonesAtRest(created);
        created.transform.SetParent(null, true);
        Object.Destroy(holder);
        return created;
    }

    private static void PoseJiggleBonesAtRest(GameObject root)
    {
        foreach (SkinnedMeshRenderer skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (skin.sharedMesh == null || skin.bones is not { } bones) continue;

            Il2CppStructArray<Matrix4x4> poses = skin.sharedMesh.bindposes;
            var boneIndex = new Dictionary<IntPtr, int>();

            for (var index = 0; index < Math.Min(bones.Length, poses.Length); index++)
            {
                if (bones[index] != null) boneIndex[bones[index].Pointer] = index;
            }

            foreach (int index in boneIndex.Values)
            {
                Transform bone = bones[index];
                if (bone.GetComponent<SoxAtkJiggleBone>() == null || bone.parent == null ||
                    !boneIndex.TryGetValue(bone.parent.Pointer, out int parent)) continue;

                bone.localRotation = (poses[parent] * poses[index].inverse).rotation;
            }
        }
    }

    private static void OwnColoredMeshes(GameObject root)
    {
        foreach (MeshColorReplacement colored in root.GetComponentsInChildren<MeshColorReplacement>(true))
        {
            OwnMesh(colored.gameObject, _ => true);
        }
    }

    private static void CopyOwnedMeshes(GameObject root)
    {
        foreach (Transform part in root.GetComponentsInChildren<Transform>(true))
        {
            OwnMesh(part.gameObject, mesh => OwnedMeshes.Contains(mesh.Pointer));
        }
    }

    private static void OwnMesh(GameObject part, Func<Mesh, bool> isCopied)
    {
        SkinnedMeshRenderer skinned = part.GetComponent<SkinnedMeshRenderer>();
        if (skinned != null && skinned.sharedMesh != null && isCopied(skinned.sharedMesh))
        {
            skinned.sharedMesh = CopyMesh(skinned.sharedMesh);
        }

        MeshFilter filter = part.GetComponent<MeshFilter>();
        if (filter != null && filter.sharedMesh != null && isCopied(filter.sharedMesh))
        {
            filter.sharedMesh = CopyMesh(filter.sharedMesh);
        }
    }

    private static Mesh CopyMesh(Mesh mesh)
    {
        Mesh copy = Object.Instantiate(mesh);
        OwnedMeshes.Add(copy.Pointer);
        return copy;
    }

    private static void FreeOwnedMeshes(GameObject root)
    {
        foreach (SkinnedMeshRenderer skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            FreeMesh(skinned.sharedMesh);
        }

        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            FreeMesh(filter.sharedMesh);
        }
    }

    private static void FreeMesh(Mesh? mesh)
    {
        if (mesh != null && OwnedMeshes.Remove(mesh.Pointer)) Object.Destroy(mesh);
    }

    private static void OwnMaterials(GameObject root)
    {
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            Il2CppReferenceArray<Material> materials = renderer.sharedMaterials;

            for (var index = 0; index < materials.Length; index++)
            {
                Material shared = materials[index];
                if (shared != null) materials[index] = new Material(shared);
            }

            renderer.sharedMaterials = materials;
        }
    }

    private static void RemoveGameplayComponents(GameObject root)
    {
        foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (!IsCosmetic(behaviour)) Object.DestroyImmediate(behaviour);
        }

        DestroyAll<Joint>(root);
        DestroyAll<Collider>(root);
        DestroyAll<Rigidbody>(root);
        DestroyAll<AudioSource>(root);

        foreach (Animator animator in root.GetComponentsInChildren<Animator>(true))
        {
            animator.enabled = false;
        }
    }

    private static bool IsCosmetic(MonoBehaviour behaviour) =>
        behaviour.TryCast<SoxAtkJiggleBone>() != null || behaviour.TryCast<SoxAtkCollider>() != null ||
        behaviour.TryCast<RiderAttachment>() != null || behaviour.TryCast<CosmeticConstraint>() != null ||
        behaviour.TryCast<VolumetricLight>() != null;

    private static void DestroyAll<T>(GameObject root) where T : Component
    {
        foreach (T component in root.GetComponentsInChildren<T>(true))
        {
            Object.DestroyImmediate(component);
        }
    }
}
