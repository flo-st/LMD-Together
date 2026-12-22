using Il2CppMegagon.Downhill.Vehicle;
using Il2CppMegagon.Downhill.Vehicle.Controller;
using LmdTogether.Core;
using UnityEngine;

namespace LmdTogether.Game;

internal static class BikeSpin
{
    private const float SpinSeconds = 1.5f;
    private const float SpinTurns = 2f;
    private const string ReadInputMethod = nameof(BikeLocomotion.Method_Private_Void_3);
    private const string CrashMethod = nameof(BikeLocomotion.Method_Private_Void_CrashReason_0);
    private const string LoseControlMethod = nameof(BikeLocomotion.Method_Private_Void_CrashReason_Boolean_0);

    private static IntPtr _bike;
    private static float _startedAt = float.NegativeInfinity;
    private static float _startHeading;
    private static byte _respawns;

    public static bool IsSpinning => Time.time - _startedAt < SpinSeconds && Level.Respawns == _respawns;

    public static void Install(HarmonyLib.Harmony harmony) =>
        GamePatches.Apply(harmony, typeof(BikeSpin), "Banana spin",
            GamePatches.Postfix(typeof(BikeLocomotion), ReadInputMethod, nameof(AfterReadInput)),
            GamePatches.Postfix(typeof(BikeLocomotion), nameof(BikeLocomotion.FixedUpdate), nameof(AfterStep)),
            GamePatches.Prefix(typeof(BikeLocomotion), CrashMethod, nameof(BeforeCrash)),
            GamePatches.Prefix(typeof(BikeLocomotion), LoseControlMethod, nameof(BeforeLoseControl)));

    public static void Start(BikeLocomotion bike)
    {
        _bike = bike.Pointer;
        _startedAt = Time.time;
        _startHeading = bike.field_Private_Single_5;
        _respawns = Level.Respawns;
    }

    private static bool IsSpinningOn(BikeLocomotion bike) => IsSpinning && bike.Pointer == _bike;

    private static void AfterReadInput(BikeLocomotion __instance)
    {
        if (!IsSpinningOn(__instance)) return;

        __instance.field_Private_Single_1 = 0f;
        __instance.field_Private_Single_2 = 0f;
    }

    private static void AfterStep(BikeLocomotion __instance)
    {
        if (!IsSpinningOn(__instance)) return;

        if (__instance.prop_Boolean_2)
        {
            _startedAt = float.NegativeInfinity;
            return;
        }

        float left = 1f - (Time.time - _startedAt) / SpinSeconds;
        float turned = 1f - left * left;
        __instance.field_Private_Single_5 = _startHeading + 360f * SpinTurns * turned;
        __instance.field_Private_Single_10 = 0f;
    }

    private static bool BeforeCrash(BikeLocomotion __instance, CrashReason __0) => !IsSpinFault(__instance, __0);

    private static bool BeforeLoseControl(BikeLocomotion __instance, CrashReason __0) => !IsSpinFault(__instance, __0);

    private static bool IsSpinFault(BikeLocomotion bike, CrashReason reason) =>
        reason == CrashReason.BackwardMovement && IsSpinningOn(bike);
}
