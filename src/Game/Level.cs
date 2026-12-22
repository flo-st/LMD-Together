using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMegagon.Downhill;
using Il2CppMegagon.Downhill.Managers;
using Il2CppMegagon.Downhill.Modifier;
using Il2CppMegagon.Downhill.TrackElements;
using Il2CppMegagon.Downhill.Tracks;
using Il2CppMegagon.Downhill.Tracks.SceneManagement;
using Il2CppMegagon.Downhill.UI.Screens;
using Il2CppMegagon.Downhill.UI.Screens.Helper;
using Il2CppTMPro;
using LmdTogether.Core;
using LmdTogether.Views;
using UnityEngine;
using UnityEngine.EventSystems;

namespace LmdTogether.Game;

internal enum LevelState
{
    Menu,
    Loading,
    Starting,
    Riding,
    Crashed,
    Leaving,
}

internal enum LevelChange
{
    None,
    Entered,
    Left,
    Exited,
}

internal sealed record TrackIdentity(
    uint Hash,
    string Name,
    Vector3[]? Checkpoints);

internal static class Level
{
    private const int FreeRiderMode = 4;
    private const int ExplorerCategory = 10;
    private const string RestartPromptName = "ShadowImage";
    private const string CheckpointSignName = "checkpoint";
    private const float PlayScreenFadeSearchSeconds = 0.25f;
    private const float PromptSearchSeconds = 2f;
    private const uint RideSalt = 0x9E3779B9u;
    private const uint FnvOffset = 2166136261u;
    private const uint FnvPrime = 16777619u;

    private static readonly Interval PlayScreenFadeSearch = new(PlayScreenFadeSearchSeconds);
    private static readonly Interval PromptSearch = new(PromptSearchSeconds);
    private static readonly List<TextMeshPro> CheckpointSigns = new();
    private static readonly HashSet<TextMeshPro> HiddenSigns = new();

    private static Action? _onLevelLoading;
    private static bool _isBackRequested;
    private static IntPtr _shownPointer;
    private static Screens _shown;
    private static CanvasGroup? _playScreenFade;
    private static CanvasGroup? _restartPromptFade;
    private static bool _isRestartPromptHidden;
    private static int _gameMode = -1;
    private static bool _hasSearchedSigns;

    public static LevelState State { get; private set; }
    public static bool IsMenuOpen { get; private set; }
    public static bool IsExiting { get; private set; }
    public static bool HasCheckpoints { get; private set; } = true;
    public static bool IsUntimed { get; private set; }
    public static TrackIdentity? Track { get; private set; }
    public static byte Respawns { get; private set; }
    public static float DailyTotalSeconds { get; private set; }
    public static bool IsInLevel => State is LevelState.Starting or LevelState.Riding or LevelState.Crashed;
    public static uint Ride => Track is { } track ? track.Hash ^ (uint) (_gameMode + 1) * RideSalt : 0;
    public static bool IsResultOpen => Shown.Result != null;
    public static bool IsPauseOpen => Shown.Pause != null;
    public static ButtonList? PauseList => Shown.Pause is { } pause && pause != null ? pause.m_buttonList : null;
    public static bool IsHighscoreOpen => Shown.Highscore != null;
    public static GameMenu? Menu => Shown.Menu is { } menu && menu != null ? menu : null;
    public static bool IsMirrored => MapMirrorModifierEffect.Method_Public_Static_Boolean_0();
    public static bool IsHudHidden => IsInLevel && IsPlayScreenCovered() && !IsAnyScreenOpen;

    public static bool IsHudOrScreenShown => (IsPlayScreenShown() && !IsPlayScreenCovered()) || IsAnyScreenOpen;

    public static PlayScreen? Hud => Shown.Hud is { } hud && hud != null ? hud : null;
    public static int Crashes => Hud is { } hud ? hud.field_Private_Int32_0 : 0;

    private static bool IsAnyScreenOpen => IsResultOpen || IsPauseOpen || IsHighscoreOpen;

    private static bool HasStarted => Safe.Read(() => PlayManager.prop_Boolean_1, true);

    private static Screens Shown
    {
        get
        {
            ScreenManager? manager = Manager<ScreenManager>.prop_T_0;
            ScreenBase? screen = manager != null ? manager.field_Private_ScreenBase_0 : null;
            IntPtr pointer = screen != null ? screen.Pointer : IntPtr.Zero;
            if (pointer == _shownPointer) return _shown;

            _shownPointer = pointer;
            PlayScreen? play = As<PlayScreen>(screen);
            _shown = new Screens(screen, As<GameMenu>(screen), play, As<PauseScreen>(screen), As<ResultScreen>(screen),
                As<HighscoreStandalone>(screen), play ?? _shown.Hud);
            return _shown;
        }
    }

    public static void Install(HarmonyLib.Harmony harmony, Action onLevelLoading)
    {
        _onLevelLoading = onLevelLoading;

        WatchLevelLoads(harmony);

        GamePatches.Apply(harmony, typeof(Level), "Crash and respawn tracking",
            GamePatches.Postfix(typeof(PlayManager), nameof(PlayManager.Method_Private_Void_PDM_12),
                nameof(AfterCrash)),
            GamePatches.Postfix(typeof(PlayManager), nameof(PlayManager.Method_Private_Void_PDM_5),
                nameof(AfterRespawn)));

        GamePatches.Apply(harmony, typeof(Level), "Exit to menu",
            GamePatches.Postfix(typeof(PauseScreen), nameof(PauseScreen.OnBackToMenu), nameof(AfterExitChosen)),
            GamePatches.Prefix(typeof(ResultScreen), nameof(ResultScreen.OnGoToGameMenu), nameof(BeforeResultExit)));
    }

    public static LevelChange Update(LocalRider? rider)
    {
        bool isPlaying = rider is { IsActive: true } && (IsPlayScreenShown() || IsAnyScreenOpen || Menu == null);

        if (isPlaying && !IsInLevel)
        {
            State = HasStarted ? LevelState.Riding : LevelState.Starting;
            Track = null;
            IsMenuOpen = false;
            IsExiting = false;
            _isBackRequested = false;
            _gameMode = MenuNavigator.CurrentGameMode;
            HasCheckpoints = _gameMode != FreeRiderMode;
            IsUntimed = MenuNavigator.LastCategory == ExplorerCategory;
            DailyTotalSeconds = 0f;

            Log.Info($"Entered level, game mode {_gameMode}, category {MenuNavigator.LastCategory}");
            return LevelChange.Entered;
        }

        if (!isPlaying && IsInLevel)
        {
            State = LevelState.Leaving;
            Track = null;
            _isBackRequested = false;
            return LevelChange.Left;
        }

        if (IsInLevel)
        {
            bool hasStarted = HasStarted;
            if (hasStarted && State == LevelState.Starting) State = LevelState.Riding;

            if (Track is null) Track = DetectTrack();

            if (DailyTotalSeconds <= 0f && IsDailyTotalShown()) DailyTotalSeconds = ReadDailyTotal();

            if (_isBackRequested && hasStarted) LeaveLevel();

            return LevelChange.None;
        }

        IsMenuOpen = Menu != null;

        if (State != LevelState.Leaving || !IsMenuOpen) return LevelChange.None;

        State = LevelState.Menu;

        Log.Info("Back in menu");
        return LevelChange.Exited;
    }

    public static void BackToMenu() => _isBackRequested = true;

    public static void ClosePause()
    {
        try
        {
            if (Shown.Pause is not { } pause || pause == null) return;

            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            pause.OnContinue();
        }
        catch (Exception error)
        {
            Log.Warning($"Closing pause failed ({error.GetBaseException().Message})");
        }
    }

    public static T? FindInScene<T>() where T : Component =>
        Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(
            screen => screen != null && screen.gameObject.scene.IsValid());

    public static T? ShownScreen<T>() where T : ScreenBase => As<T>(Shown.Screen);

    public static void HideResult(bool isHidden)
    {
        if (Shown.Result is not { } result || result == null) return;

        CanvasGroup group = Ui.GetOrAddCanvasGroup(result);
        group.alpha = isHidden ? 0f : 1f;
        group.blocksRaycasts = !isHidden;
    }

    public static void HideRestartPrompt(bool isHidden)
    {
        if (_restartPromptFade == null)
        {
            if (!isHidden || !PromptSearch.HasElapsed()) return;

            _restartPromptFade = FindRestartPromptFade();
            if (_restartPromptFade == null) return;

            _isRestartPromptHidden = !isHidden;
        }

        if (isHidden == _isRestartPromptHidden) return;

        _isRestartPromptHidden = isHidden;
        Ui.SetAlpha(_restartPromptFade, isHidden ? 0f : 1f);
    }

    public static void HideCheckpointSigns(bool isHidden)
    {
        if (!isHidden)
        {
            foreach (TextMeshPro sign in HiddenSigns)
            {
                if (sign != null) sign.enabled = true;
            }

            HiddenSigns.Clear();
            CheckpointSigns.Clear();
            _hasSearchedSigns = false;
            return;
        }

        if (!_hasSearchedSigns)
        {
            _hasSearchedSigns = true;
            FindCheckpointSigns();
        }

        foreach (TextMeshPro sign in CheckpointSigns)
        {
            if (sign == null || !sign.enabled) continue;

            sign.enabled = false;
            HiddenSigns.Add(sign);
        }
    }

    private static void WatchLevelLoads(HarmonyLib.Harmony harmony)
    {
        var prefix = new HarmonyMethod(typeof(Level), nameof(BeforeLevelLoad));
        var patched = 0;

        foreach (MethodInfo loader in typeof(PlaySceneManager).GetMethods(
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (loader.GetParameters().Count(parameter => parameter.ParameterType == typeof(string)) < 2) continue;

            try
            {
                harmony.Patch(loader, prefix: prefix);
                patched++;
            }
            catch (Exception error)
            {
                Log.Failure($"Level hook {loader.Name}", error);
            }
        }

        if (patched == 0) Log.Warning("Level load hook failed");
    }

    private static void BeforeLevelLoad()
    {
        if (State == LevelState.Menu) State = LevelState.Loading;

        _onLevelLoading?.Invoke();
    }

    private static void AfterCrash()
    {
        if (IsInLevel) State = LevelState.Crashed;
    }

    private static void AfterExitChosen() => IsExiting = true;

    private static void BeforeResultExit(ResultScreen __instance)
    {
        if (IsTakingInput(__instance)) IsExiting = true;
    }

    private static bool IsTakingInput(ResultScreen result) =>
        result.field_Private_List_1_ScreenElement_0 is { Count: 0 };

    private static bool IsDailyTotalShown()
    {
        if (Shown.Result is not { } result || result == null) return false;

        ResultScreenOverview? overview = result.m_overview;
        ResultSectionEntry? total = overview != null ? overview.m_dailyTotalTimeRow : null;
        return total != null && total.gameObject.activeInHierarchy;
    }

    private static float ReadDailyTotal()
    {
        if (!LocalRider.TryReadRun(out RunTimes run) || run.TotalSeconds <= 0f) return 0f;

        int crashes = Crashes;
        return Safe.Read(
            () => RandomChallengeManager.Method_Public_Static_Single_Single_Int32_PDM_0(run.TotalSeconds, crashes), 0f);
    }

    private static void AfterRespawn()
    {
        Respawns++;
        DailyTotalSeconds = 0f;
        if (State == LevelState.Crashed) State = LevelState.Riding;
    }

    private static void LeaveLevel()
    {
        Screens shown = Shown;
        if (shown.Result is { } waiting && waiting != null && !IsTakingInput(waiting)) return;

        _isBackRequested = false;

        try
        {
            if (shown.Result != null) shown.Result.OnGoToGameMenu();
            else if (shown.Pause != null) shown.Pause.OnBackToMenu();
            else GameStateManager.Method_Public_Static_Void_1();
        }
        catch (Exception error)
        {
            Log.Warning($"Back to menu failed ({error.GetBaseException().Message})");
        }
    }

    private static bool IsPlayScreenShown() => Shown.Play != null;

    private static bool IsPlayScreenCovered()
    {
        PlayScreen? hud = Shown.Hud;

        if (_playScreenFade == null && hud != null && PlayScreenFadeSearch.HasElapsed())
        {
            _playScreenFade = hud.GetComponent<CanvasGroup>();
        }

        return _playScreenFade != null && _playScreenFade.alpha <= 0f;
    }

    private static T? As<T>(ScreenBase? screen) where T : ScreenBase => screen != null ? screen.TryCast<T>() : null;

    private static TrackIdentity? DetectTrack()
    {
        TrackRoute? route = Safe.Read(() => PlayManager.prop_TrackRoute_0, null);
        if (route == null || string.IsNullOrEmpty(route.m_trackRouteID)) return null;

        string? name = route.m_trackRouteInfo?.m_fullTrackRouteID;
        if (string.IsNullOrEmpty(name)) return null;

        return new TrackIdentity(ComputeHash(name), name, ReadCheckpoints(route));
    }

    private static Vector3[]? ReadCheckpoints(TrackRoute route)
    {
        Il2CppReferenceArray<TrackCheckpoint>? checkpoints = route.m_checkpoints;
        if (checkpoints is null || checkpoints.Length == 0) return null;

        int sections = LocalRider.SectionCount;
        int spawnPoints = sections > 0 ? Math.Clamp(checkpoints.Length - sections, 0, checkpoints.Length - 1) : 0;
        var positions = new Vector3[checkpoints.Length - spawnPoints];

        for (var index = 0; index < positions.Length; index++)
        {
            TrackCheckpoint checkpoint = checkpoints[spawnPoints + index];
            if (checkpoint == null) return null;

            positions[index] = checkpoint.transform.position;
        }

        return positions;
    }

    private static void FindCheckpointSigns()
    {
        foreach (TextMeshPro text in Resources.FindObjectsOfTypeAll<TextMeshPro>())
        {
            if (text == null || !text.gameObject.scene.IsValid()) continue;

            if (IsUnderCheckpoint(text.transform)) CheckpointSigns.Add(text);
        }
    }

    private static bool IsUnderCheckpoint(Transform transform)
    {
        for (Transform? current = transform; current != null; current = current.parent)
        {
            if (current.name.Contains(CheckpointSignName, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static CanvasGroup? FindRestartPromptFade()
    {
        PlayScreen? hud = Shown.Hud;
        CanvasGroup? panel = hud != null && hud.m_restartPanel != null ? hud.m_restartPanel.m_restartPanel : null;
        Transform? prompt = panel != null ? FindChild(panel.transform, RestartPromptName) : null;
        return prompt != null ? Ui.GetOrAddCanvasGroup(prompt) : null;
    }

    private static Transform? FindChild(Transform root, string name)
    {
        foreach (Transform node in root.GetComponentsInChildren<Transform>(true))
        {
            if (node.name == name) return node;
        }

        return null;
    }

    private static uint ComputeHash(string text) =>
        text.Aggregate(FnvOffset, (hash, character) => (hash ^ character) * FnvPrime);

    private readonly record struct Screens(
        ScreenBase? Screen,
        GameMenu? Menu,
        PlayScreen? Play,
        PauseScreen? Pause,
        ResultScreen? Result,
        HighscoreStandalone? Highscore,
        PlayScreen? Hud);
}
