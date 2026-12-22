using System.Reflection;
using LmdTogether.Core;
using LmdTogether.Network;
using UnityEngine;

namespace LmdTogether.Game;

internal static class DroneBridge
{
    private const string ModType = "LMDDrone.Mod, LMDDrone";

    private static readonly Lazy<DroneApi?> Api = new(FindApi);

    public static bool IsFlying => ReadPose() is not null;

    public static DronePose? ReadPose()
    {
        if (Api.Value is not { } api) return null;

        try
        {
            return api.IsFlying() ? new DronePose(api.Position(), api.Rotation()) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static DroneApi? FindApi()
    {
        Type? mod = Type.GetType(ModType);
        if (mod is null) return null;

        Func<bool>? isFlying = FindGetter<bool>(mod, "Flying");
        Func<Vector3>? position = FindGetter<Vector3>(mod, "Position");
        Func<Quaternion>? rotation = FindGetter<Quaternion>(mod, "Rotation");
        if (isFlying is null || position is null || rotation is null)
        {
            Log.Warning("LMD Drone version unsupported, ghost drones off");
            return null;
        }

        return new DroneApi(isFlying, position, rotation);
    }

    private static Func<T>? FindGetter<T>(Type type, string name)
    {
        PropertyInfo? property = type.GetProperty(name, BindingFlags.Static | BindingFlags.Public);
        if (property is null || property.PropertyType != typeof(T)) return null;

        return property.GetMethod?.CreateDelegate<Func<T>>();
    }

    private sealed record DroneApi(Func<bool> IsFlying, Func<Vector3> Position, Func<Quaternion> Rotation);
}
