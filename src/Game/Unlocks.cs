using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMegagon.Downhill;
using Il2CppMegagon.Downhill.Progression;
using LmdTogether.Core;

namespace LmdTogether.Game;

internal static class Unlocks
{
    private const float RefreshSeconds = 30f;
    private const EnumPublicSealedva5v2 Day = (EnumPublicSealedva5v2) 1;
    private const EnumPublicSealedva5v2 Night = (EnumPublicSealedva5v2) 2;

    private static readonly Interval Refresh = new(RefreshSeconds);
    private static readonly EnumPublicSealedva5v2[] RideableTimes = { Day, Night };

    private static string[] _locked = Array.Empty<string>();
    private static bool _isStale = true;

    public static string CurrentMountainId => TryRead(() => ShownMountain is { } mountain ? mountain.ID : null);

    public static string CurrentTrailId =>
        TryRead(() => MountainManager.Method_Public_Static_ObjectPublicInm_StObm_InStUnique_0()?.m_fullTrackRouteID);

    public static int MountainCount =>
        Safe.Read(() => MountainManager.Method_Public_Static_List_1_Mountain_Boolean_PDM_0(false).Count, -1);

    public static int TrailCount => Safe.Read(CountTrails, -1);

    public static string[] Locked
    {
        get
        {
            if (_isStale || Refresh.HasElapsed())
            {
                _isStale = false;
                _locked = FindLocked();
            }

            return _locked;
        }
    }

    private static Mountain? ShownMountain =>
        MountainManager.Method_Public_Static_Mountain_0() is { } mountain && mountain != null ? mountain : null;

    public static string TrailIdAt(int index) => TryRead(() =>
        MountainManager.Method_Public_Static_ObjectPublicInm_StObm_InStUnique_Int32_0(index)?.m_fullTrackRouteID);

    public static void Invalidate() => _isStale = true;

    public static string MountainKey(string mountainId, int timeOfDay) =>
        mountainId.Length > 0 ? $"{mountainId}/{timeOfDay}" : string.Empty;

    public static string TrailKey(string trailId, int timeOfDay) =>
        trailId.Length > 0 ? $"{trailId}/{timeOfDay}" : string.Empty;

    public static string ModeKey(string trailId, int timeOfDay, int category) =>
        trailId.Length > 0 ? $"{trailId}/{timeOfDay}/{category}" : string.Empty;

    private static string[] FindLocked()
    {
        try
        {
            var locked = new List<string>();
            Dictionary<Mode, bool> modes = ReadModes();
            HashSet<string> closedTrails = ClosedTrails(modes);
            Il2CppSystem.Collections.Generic.List<Mountain> mountains =
                MountainManager.Method_Public_Static_List_1_Mountain_Boolean_PDM_0(false);

            for (var index = 0; index < mountains.Count; index++)
            {
                Mountain mountain = mountains[index];
                if (mountain == null) continue;

                if (!mountain.IsOwned || !mountain.IsPlayable) locked.Add(mountain.ID);
                else AddLockedTrails(mountain, closedTrails, locked);
            }

            AddLockedModes(modes, locked);

            return locked.ToArray();
        }
        catch (Exception error)
        {
            Log.Failure("Unlock read", error);
            return Array.Empty<string>();
        }
    }

    private static int CountTrails()
    {
        Il2CppReferenceArray<SubMountain>? areas = ShownMountain is { } mountain ? mountain.m_subMountains : null;
        if (areas == null) return -1;

        var trails = 0;

        for (var area = 0; area < areas.Count; area++)
        {
            trails += areas[area].m_trackRouteInfos.Count;
        }

        return trails;
    }

    private static void AddLockedTrails(Mountain mountain, HashSet<string> closedTrails, List<string> locked)
    {
        Il2CppReferenceArray<SubMountain> areas = mountain.m_subMountains;

        foreach (EnumPublicSealedva5v2 time in RideableTimes)
        {
            var trails = 0;
            var lockedCount = 0;

            for (var area = 0; area < areas.Count; area++)
            {
                foreach (ObjectPublicInm_StObm_InStUnique? trail in areas[area].m_trackRouteInfos)
                {
                    trails++;
                    string key = TrailKey(trail.m_fullTrackRouteID, (int) time);
                    bool isOpen = trail.Method_Public_Boolean_EnumPublicSealedva5v2_0(time);
                    if (isOpen && !closedTrails.Contains(key)) continue;

                    lockedCount++;
                    locked.Add(key);
                }
            }

            if (trails > 0 && lockedCount == trails) locked.Add(MountainKey(mountain.ID, (int) time));
        }
    }

    private static HashSet<string> ClosedTrails(Dictionary<Mode, bool> modes)
    {
        var open = new HashSet<string>();
        var all = new HashSet<string>();

        foreach ((Mode mode, bool isPlayable) in modes)
        {
            string trail = TrailKey(mode.Trail, mode.TimeOfDay);
            all.Add(trail);
            if (isPlayable) open.Add(trail);
        }

        all.ExceptWith(open);
        return all;
    }

    private static Dictionary<Mode, bool> ReadModes()
    {
        var playable = new Dictionary<Mode, bool>();
        Il2CppSystem.Collections.Generic.List<ProgressionEntry> entries =
            ProgressionManager.prop_ProgressionDB_0.m_progressionEntries;

        for (var index = 0; index < entries.Count; index++)
        {
            ProgressionEntry entry = entries[index];
            Condition? condition = entry != null ? entry.condition : null;
            if (condition == null || string.IsNullOrEmpty(condition.fullTrackRouteID)) continue;

            var key = new Mode(
                condition.fullTrackRouteID,
                Convert.ToInt32(condition.timeOfDay),
                Convert.ToInt32(condition.category));
            playable[key] = playable.GetValueOrDefault(key) || entry!.playable;
        }

        return playable;
    }

    private static void AddLockedModes(Dictionary<Mode, bool> playable, List<string> locked)
    {
        var lockedKeys = locked.ToHashSet();

        foreach ((Mode mode, bool isPlayable) in playable)
        {
            string mountainId = mode.Trail.Split('_')[0];
            if (isPlayable || lockedKeys.Contains(mountainId)) continue;

            if (!lockedKeys.Contains(TrailKey(mode.Trail, mode.TimeOfDay)))
            {
                locked.Add(ModeKey(mode.Trail, mode.TimeOfDay, mode.Category));
            }
        }
    }

    private static string TryRead(Func<string?> read) => Safe.Read(read, string.Empty);

    private readonly record struct Mode(string Trail, int TimeOfDay, int Category);
}
