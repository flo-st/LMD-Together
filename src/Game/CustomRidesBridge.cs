using System.Reflection;
using LmdTogether.Core;

namespace LmdTogether.Game;

internal static class CustomRidesBridge
{
    public const string MenuName = "CustomRidesMenu";

    private const string AssemblyName = "LMDCustomRides";
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static Func<bool>? _canStartRide;
    private static Func<bool>? _canStartPlaylist;
    private static Func<bool>? _isTabOpen;
    private static Func<int>? _currentPage;
    private static Func<bool>? _isPlaylistRunning;
    private static PropertyInfo? _currentRide;
    private static PropertyInfo? _startProblem;
    private static MethodInfo? _parseRide;
    private static MethodInfo? _startRide;
    private static MethodInfo? _applyRide;
    private static int _playlistsPage = -1;
    private static bool _isStartingForLobby;

    public static bool IsInstalled { get; private set; }
    public static bool IsTabOpen => _isTabOpen is { } read && Safe.Read(read, false);
    public static bool IsPlaylistRunning => _isPlaylistRunning is { } read && Safe.Read(read, false);
    public static bool IsPlaylistsPageOpen =>
        IsTabOpen && _currentPage is { } read && Safe.Read(read, -1) == _playlistsPage;
    public static string CurrentRideCode => TryRead(_currentRide)?.ToString() ?? string.Empty;

    public static void Install(HarmonyLib.Harmony harmony, Func<bool> canStartRide, Func<bool> canStartPlaylist)
    {
        Type? rideCode = Find("RideCode");
        Type? playlist = Find("Playlist");
        Type? runner = Find("Game.PlaylistRunner");
        Type? tab = Find("Game.CustomTab");
        Type? rides = Find("Game.CustomRides");
        Type? session = Find("Game.CustomSession");
        if (rideCode is null) return;

        if (playlist is null || runner is null || tab is null || rides is null || session is null)
        {
            Log.Warning("Custom Rides version unsupported");
            return;
        }

        _canStartRide = canStartRide;
        _canStartPlaylist = canStartPlaylist;
        _isTabOpen = FindGetter<bool>(tab, "InCustomMenu");
        _currentPage = FindGetter<int>(tab, "CurrentPage");
        if (tab.GetField("PlaylistsPage", Static)?.GetValue(null) is int playlists) _playlistsPage = playlists;

        _currentRide = session.GetProperty("Ride", Static);
        _startProblem = runner.GetProperty("Problem", Static);
        _isPlaylistRunning = FindGetter<bool>(runner, "Running");
        _parseRide = rideCode.GetMethod("TryParse", Static, new[] { typeof(string), rideCode.MakeByRefType() });
        _startRide = runner.GetMethod("StartSingle", Static, new[] { rideCode });
        _applyRide = rides.GetMethod("Apply", Static, new[] { rideCode });

        bool isPatched = GamePatches.Apply(harmony, typeof(CustomRidesBridge), "Custom Rides lobby starts",
            new GamePatch(rides.GetMethod("Start", Static, new[] { rideCode }), Prefix: nameof(BeforeRideStart)),
            new GamePatch(runner.GetMethod("Start", Static, new[] { playlist }), Prefix: nameof(BeforePlaylistStart)));

        IsInstalled = isPatched && _isTabOpen is not null && _parseRide is not null && _startRide is not null;
        if (!IsInstalled) Log.Warning("Custom Rides version unsupported");
    }

    public static bool StartForLobby(string code, out string problem)
    {
        problem = string.Empty;
        if (!IsInstalled || !IsTabOpen) return false;

        _isStartingForLobby = true;

        try
        {
            if (ParseRide(code) is not { } ride)
            {
                problem = $"unknown ride code {code}";
                return false;
            }

            if (_startRide!.Invoke(null, new[] { ride }) is true) return true;

            problem = TryRead(_startProblem) as string ?? code;
            return false;
        }
        catch (Exception error)
        {
            problem = error.GetBaseException().Message;
            return false;
        }
        finally
        {
            _isStartingForLobby = false;
        }
    }

    public static void ShowForLobby(string code)
    {
        if (!IsInstalled || !IsTabOpen || _applyRide is null) return;

        try
        {
            if (ParseRide(code) is { } ride) _applyRide.Invoke(null, new[] { ride });
        }
        catch (Exception error)
        {
            Log.Warning($"Showing host's ride failed ({error.GetBaseException().Message})");
        }
    }

    private static Type? Find(string name) => Type.GetType($"{AssemblyName}.{name}, {AssemblyName}");

    private static object? ParseRide(string code)
    {
        object?[] args = { code, null };
        return _parseRide!.Invoke(null, args) is true ? args[1] : null;
    }

    private static bool BeforeRideStart(ref bool __result) => _isStartingForLobby || Allow(_canStartRide, ref __result);

    private static bool BeforePlaylistStart(ref bool __result) => Allow(_canStartPlaylist, ref __result);

    private static bool Allow(Func<bool>? canStart, ref bool result)
    {
        if (canStart?.Invoke() != false) return true;

        result = false;
        return false;
    }

    private static object? TryRead(PropertyInfo? property) => Safe.Read(() => property?.GetValue(null), null);

    private static Func<T>? FindGetter<T>(Type type, string name)
    {
        PropertyInfo? property = type.GetProperty(name, Static);
        if (property is null || property.PropertyType != typeof(T)) return null;

        return property.GetMethod?.CreateDelegate<Func<T>>();
    }
}
