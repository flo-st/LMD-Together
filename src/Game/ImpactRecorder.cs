using Il2CppFMOD.Studio;
using Il2CppFMODUnity;
using Il2CppMegagon.Downhill.Audio;
using LmdTogether.Audio;
using LmdTogether.Core;
using LmdTogether.Network;
using UnityEngine;

namespace LmdTogether.Game;

internal static class ImpactRecorder
{
    private const int MaxPending = 16;
    private const int MaxRemembered = 64;
    private const float MaxAgeSeconds = 0.25f;
    private const string BikeImpactMethod =
        nameof(BikeSound.Method_Private_Void_EventDescription_EventInstance_String_Single_PDM_0);

    private static readonly Func<RagdollSounds, EventInstance>[] RagdollInstances = typeof(RagdollSounds)
        .GetProperties()
        .Where(property => property.PropertyType == typeof(EventInstance) && property.GetMethod is not null)
        .Select(property => property.GetMethod!.CreateDelegate<Func<RagdollSounds, EventInstance>>())
        .ToArray();

    private static readonly List<(float RecordedAt, SoundEvent Sound)> Pending = new();
    private static readonly HashSet<IntPtr> Recorded = new();

    private static IntPtr[] _instances = new IntPtr[8];

    public static void Install(HarmonyLib.Harmony harmony) =>
        GamePatches.Apply(harmony, typeof(ImpactRecorder), "Impact sounds",
            GamePatches.Postfix(
                typeof(RagdollSounds),
                nameof(RagdollSounds.Method_Private_Void_Single_Single_0),
                nameof(AfterRagdollImpact)),
            GamePatches.Postfix(typeof(BikeSound), BikeImpactMethod, nameof(AfterBikeImpact)));

    public static void Write(ref PacketWriter packet, Vector3 origin)
    {
        float oldest = Time.unscaledTime - MaxAgeSeconds;

        for (int index = Pending.Count - 1; index >= 0; index--)
        {
            if (Pending[index].RecordedAt < oldest) Pending.RemoveAt(index);
        }

        packet.WriteByte((byte) Pending.Count);

        foreach ((_, SoundEvent sound) in Pending)
        {
            sound.Write(ref packet, origin);
        }

        Pending.Clear();
    }

    private static void AfterRagdollImpact(RagdollSounds __instance)
    {
        try
        {
            foreach (Func<RagdollSounds, EventInstance> readInstance in RagdollInstances)
            {
                IntPtr instance = readInstance(__instance).handle;
                if (instance != IntPtr.Zero) Record(instance);
            }
        }
        catch (Exception error)
        {
            Log.Failure("Impact record", error);
        }
    }

    private static void AfterBikeImpact(BikeSound __instance)
    {
        try
        {
            RecordNewInstances(RuntimeManager.GetEventDescription(__instance.BikeFrontImpactEvent).handle);
            RecordNewInstances(RuntimeManager.GetEventDescription(__instance.BikeRearImpactEvent).handle);
            if (Recorded.Count > MaxRemembered) Recorded.Clear();
        }
        catch (Exception error)
        {
            Log.Failure("Bike impact record", error);
        }
    }

    private static void RecordNewInstances(IntPtr description)
    {
        int count = FmodStudio.CopyInstances(description, ref _instances);

        for (var index = 0; index < count; index++)
        {
            if (Recorded.Add(_instances[index])) Record(_instances[index]);
        }
    }

    private static void Record(IntPtr instance)
    {
        if (Pending.Count >= MaxPending ||
            FmodStudio.GetDescription(instance, out IntPtr description) != FmodStudio.Ok ||
            FmodStudio.GetEventId(description, out Guid eventId) != FmodStudio.Ok ||
            FmodStudio.Get3DAttributes(instance, out FmodAttributes attributes) != FmodStudio.Ok)
        {
            return;
        }

        var position = new Vector3(attributes.Position.X, attributes.Position.Y, attributes.Position.Z);

        Pending.Add((Time.unscaledTime, new SoundEvent(eventId, position, FmodStudio.ListParameters(instance))));
    }
}
