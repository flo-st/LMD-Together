using System.Reflection;
using HarmonyLib;
using Il2CppFMOD.Studio;
using Il2CppMegagon.Downhill.Audio;
using Il2CppMegagon.Downhill.Input;
using Il2CppMegagon.Downhill.Vehicle.Controller;
using LmdTogether.Audio;
using LmdTogether.Core;
using UnityEngine;

namespace LmdTogether.Game;

internal static class BikeParking
{
    private static readonly List<Rigidbody> Bodies = new();
    private static readonly List<Renderer> Renderers = new();
    private static readonly List<IntPtr> Sounds = new();

    private static readonly PropertyInfo[] SoundInstances = typeof(BikeSound).GetProperties()
        .Where(property => property.PropertyType == typeof(EventInstance))
        .ToArray();

    private static IntPtr _parked;
    private static IntPtr _heldBike;
    private static float _hold;

    public static bool IsParked => _parked != IntPtr.Zero;

    public static void Install(HarmonyLib.Harmony harmony) =>
        GamePatches.Apply(harmony, typeof(BikeParking), "Bike parking",
            GamePatches.Prefix(typeof(BikeLocomotion), nameof(BikeLocomotion.FixedUpdate), nameof(KeepsStandingHold)),
            GamePatches.Prefix(typeof(BikeLocomotion), nameof(BikeLocomotion.Method_Private_Void_CrashReason_0),
                nameof(IsNotParked)),
            GamePatches.Prefix(typeof(BikeLocomotion), nameof(BikeLocomotion.Method_Private_Void_CrashReason_Boolean_0),
                nameof(IsNotParked)),
            new GamePatch(AccessTools.PropertyGetter(typeof(InputMethod_AdaptiveSwitch),
                nameof(InputMethod_AdaptiveSwitch.prop_Boolean_4)), Postfix: nameof(AfterFirstInput)));

    public static void Park(LocalRider rider)
    {
        if (IsParked || rider.Bike.GetComponent<BikeLocomotion>() is not { } locomotion) return;

        _parked = locomotion.Pointer;
        Transform? physicsRoot = rider.PhysicsRoot;
        IEnumerable<Rigidbody> bodies = rider.Bike.GetComponentsInChildren<Rigidbody>(true);
        if (physicsRoot != null) bodies = bodies.Concat(physicsRoot.GetComponentsInChildren<Rigidbody>(true));

        foreach (Rigidbody body in bodies.Where(body => !body.isKinematic))
        {
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            Bodies.Add(body);
        }

        foreach (Renderer renderer in rider.Bike.GetComponentsInChildren<Renderer>(true).Where(item => item.enabled))
        {
            renderer.enabled = false;
            Renderers.Add(renderer);
        }

        foreach (BikeSound sound in rider.Bike.GetComponentsInChildren<BikeSound>(true))
        {
            foreach (PropertyInfo property in SoundInstances)
            {
                IntPtr instance = ((EventInstance) property.GetValue(sound)!).handle;
                if (instance == IntPtr.Zero || FmodStudio.SetVolume(instance, 0f) != FmodStudio.Ok) continue;

                Sounds.Add(instance);
            }
        }
    }

    public static void Unpark()
    {
        if (!IsParked) return;

        foreach (Rigidbody body in Bodies.Where(body => body != null))
        {
            body.isKinematic = false;
        }

        foreach (Renderer renderer in Renderers.Where(renderer => renderer != null))
        {
            renderer.enabled = true;
        }

        foreach (IntPtr instance in Sounds)
        {
            FmodStudio.SetVolume(instance, 1f);
        }

        Sounds.Clear();
        Bodies.Clear();
        Renderers.Clear();

        _parked = IntPtr.Zero;
    }

    private static bool IsNotParked(BikeLocomotion __instance) => __instance.Pointer != _parked;

    private static bool KeepsStandingHold(BikeLocomotion __instance)
    {
        if (!IsNotParked(__instance)) return false;

        if (!InputPause.IsActive)
        {
            _heldBike = __instance.Pointer;
            _hold = __instance.field_Private_Single_3;
        }
        else if (__instance.Pointer == _heldBike && _hold > 0f)
        {
            __instance.field_Private_Single_3 = _hold;
        }

        return true;
    }

    private static void AfterFirstInput(ref bool __result)
    {
        if (IsParked) __result = false;
    }
}
