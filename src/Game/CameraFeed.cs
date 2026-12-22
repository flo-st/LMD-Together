using Il2CppMegagon.Downhill.Cameras;
using Il2CppMegagon.Downhill.Cameras.Modifier;
using Il2CppMegagon.Downhill.Players;
using LmdTogether.Core;
using UnityEngine;

namespace LmdTogether.Game;

internal static class CameraFeed
{
    private const float LookHeight = 1f;
    private const float LeadSeconds = 0.165f;
    private const float SmoothingSeconds = 0.15f;
    private const string Getter = "Method_Public_Virtual_Final_New_get_";
    private const float SamplerSearchSeconds = 1f;

    private static readonly Interval SamplerSearch = new(SamplerSearchSeconds);

    private static Vector3 _position;
    private static Vector3 _velocity;
    private static Vector3 _forward = Vector3.forward;
    private static CameraModifierSampler? _sampler;
    private static Transform? _samplerTarget;

    public static bool IsActive { get; private set; }

    public static void Install(HarmonyLib.Harmony harmony) =>
        GamePatches.Apply(harmony, typeof(CameraFeed), "Spectator camera",
            GamePatches.Postfix(typeof(PlayerCameraTarget), Getter + "Vector3_0", nameof(AfterLook)),
            GamePatches.Postfix(typeof(PlayerCameraTarget), Getter + "Vector3_1", nameof(AfterLead)),
            GamePatches.Postfix(typeof(PlayerCameraTarget), Getter + "Vector3_2", nameof(AfterLook)),
            GamePatches.Postfix(typeof(PlayerCameraTarget), Getter + "Vector3_3", nameof(AfterForward)),
            GamePatches.Postfix(typeof(PlayerCameraTarget), Getter + "Single_2", nameof(AfterSpeed)));

    public static void Feed(Transform bike, Vector3 position, Quaternion rotation, Vector3 velocity)
    {
        float factor = IsActive ? 1f - Mathf.Exp(-Time.unscaledDeltaTime / SmoothingSeconds) : 1f;
        IsActive = true;
        _position = position;
        _velocity = Vector3.Lerp(_velocity, velocity, factor);
        _forward = Vector3.Slerp(_forward, rotation * Vector3.forward, factor);

        FollowZones(bike);
    }

    public static void Stop()
    {
        IsActive = false;
        if (_sampler != null && _samplerTarget != null) _sampler.field_Private_Transform_0 = _samplerTarget;

        _sampler = null;
        _samplerTarget = null;
    }

    private static void FollowZones(Transform bike)
    {
        if (_sampler == null && SamplerSearch.HasElapsed())
        {
            PlayCamera? playCamera = GameCameras.Play;
            DynamicCamera? camera = playCamera != null ? playCamera.GetComponent<DynamicCamera>() : null;
            _sampler = camera != null ? camera.field_Private_CameraModifierSampler_0 : null;
            _samplerTarget = _sampler != null ? _sampler.field_Private_Transform_0 : null;
        }

        if (_sampler != null && _sampler.field_Private_Transform_0 != bike) _sampler.field_Private_Transform_0 = bike;
    }

    private static Vector3 Look() => _position + Vector3.up * LookHeight;

    private static void AfterLook(ref Vector3 __result)
    {
        if (IsActive) __result = Look();
    }

    private static void AfterLead(ref Vector3 __result)
    {
        if (IsActive) __result = Look() + _velocity * LeadSeconds;
    }

    private static void AfterForward(ref Vector3 __result)
    {
        if (IsActive) __result = _forward;
    }

    private static void AfterSpeed(ref float __result)
    {
        if (IsActive) __result = _velocity.magnitude;
    }
}
