using System.Reflection;
using HarmonyLib;

namespace LmdTogether.Core;

internal readonly record struct GamePatch(MethodBase? Target, string? Prefix = null, string? Postfix = null);

internal static class GamePatches
{
    public static bool Apply(HarmonyLib.Harmony harmony, Type owner, string feature, params GamePatch[] patches)
    {
        var targets = new List<(MethodBase Target, GamePatch Patch)>();
        var applied = new List<(MethodBase Target, MethodInfo Method)>();

        try
        {
            foreach (GamePatch patch in patches)
            {
                if (patch.Target is not { } target)
                {
                    throw new MissingMethodException(owner.Name, patch.Prefix ?? patch.Postfix);
                }

                targets.Add((target, patch));
            }

            foreach ((MethodBase target, GamePatch patch) in targets)
            {
                HarmonyMethod? prefix = patch.Prefix is null ? null : new HarmonyMethod(owner, patch.Prefix);
                HarmonyMethod? postfix = patch.Postfix is null ? null : new HarmonyMethod(owner, patch.Postfix);

                harmony.Patch(target, prefix, postfix);
                if (prefix is not null) applied.Add((target, prefix.method));

                if (postfix is not null) applied.Add((target, postfix.method));
            }

            return true;
        }
        catch (Exception error)
        {
            foreach ((MethodBase target, MethodInfo method) in applied)
            {
                harmony.Unpatch(target, method);
            }

            Log.Warning($"{feature} off ({error.GetBaseException().Message})");
            return false;
        }
    }

    public static GamePatch Prefix(Type type, string method, string prefix) =>
        new(AccessTools.Method(type, method), Prefix: prefix);

    public static GamePatch Postfix(Type type, string method, string postfix) =>
        new(AccessTools.Method(type, method), Postfix: postfix);
}
