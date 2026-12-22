using UnityEngine;

namespace LmdTogether.Core;

public static class Spectating
{
    public static bool IsWatching { get; private set; }
    public static Transform? Bike { get; private set; }
    public static Transform? Ragdoll { get; private set; }
    public static Transform? Drone { get; private set; }

    internal static void Watch(Transform bike, Transform? ragdoll, Transform? drone)
    {
        IsWatching = true;
        Bike = bike;
        Ragdoll = ragdoll;
        Drone = drone;
    }

    internal static void Stop()
    {
        IsWatching = false;
        Bike = null;
        Ragdoll = null;
        Drone = null;
    }
}
