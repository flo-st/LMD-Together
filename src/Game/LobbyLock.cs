using Il2CppMegagon.Downhill.UI.Screens;
using LmdTogether.Core;
using UnityEngine;
using UnityEngine.UI;

namespace LmdTogether.Game;

internal enum GameInput
{
    Accept,
    Back,
    Tab,
    Selection,
    Restart,
    RestartCheckpoint,
}

internal static class LobbyLock
{
    private const string Selection = nameof(BeforeSelection);
    private const string Restart = nameof(BeforeRestart);

    private const float DimmedAlpha = 0.35f;
    private const string Navigation = "GameMenuScreen_Group/GameMenuElements/NavigationAndPlayerName/MainNavigation/";
    private const float RefreshSeconds = 0.25f;

    private static readonly (Type Type, string Method, string Prefix)[] Patches =
    {
        (typeof(GameMenu), nameof(GameMenu.OnActionButton), nameof(BeforeAccept)),
        (typeof(GameMenu), nameof(GameMenu.OnBackButton), nameof(BeforeBack)),
        (typeof(GameMenu), nameof(GameMenu.OnNextMenuButton), nameof(BeforeTab)),
        (typeof(GameMenu), nameof(GameMenu.OnPreviousMenuButton), nameof(BeforeTab)),
        (typeof(MountainSelectionScreen), nameof(MountainSelectionScreen.ShowNextMountain), Selection),
        (typeof(MountainSelectionScreen), nameof(MountainSelectionScreen.ShowPreviousMountain), Selection),
        (typeof(MountainSelectionScreen), nameof(MountainSelectionScreen.ToggleTimeOfDay), Selection),
        (typeof(RouteSelectionScreen), nameof(RouteSelectionScreen.SetNextRoute), Selection),
        (typeof(RouteSelectionScreen), nameof(RouteSelectionScreen.SetPreviousRoute), Selection),
        (typeof(ModeSelectionScreen), nameof(ModeSelectionScreen.SetNextCategory), Selection),
        (typeof(ModeSelectionScreen), nameof(ModeSelectionScreen.SetPreviousCategory), Selection),
        (typeof(PauseScreen), nameof(PauseScreen.OnRestartRun), Restart),
        (typeof(PauseScreen), nameof(PauseScreen.OnRestartCheckpoint), nameof(BeforeRestartCheckpoint)),
        (typeof(ResultScreen), nameof(ResultScreen.OnRestart), Restart),
    };

    private static readonly (GameInput Input, string Path)[] MenuButtons =
    {
        (GameInput.Tab, Navigation + "Image_LeftBumper"),
        (GameInput.Tab, Navigation + "Image_RightBumper"),
    };

    private static readonly (GameInput Input, string Path)[] PauseButtons =
    {
        (GameInput.RestartCheckpoint, "ListButton_RestartCheckpoint"),
        (GameInput.Restart, "ListButton_RestartRun"),
    };

    private static readonly HashSet<string> SelectionButtons = new(StringComparer.Ordinal)
    {
        "Image_NextButton",
        "Image_PreviousButton",
        "Image_LeftButton",
        "Image_RightButton",
    };

    private static readonly Interval Refresh = new(RefreshSeconds);
    private static readonly Dictionary<IntPtr, Graphic[]> Graphics = new();
    private static readonly HashSet<IntPtr> Dimmed = new();
    private static readonly Targets SelectionTargets = new(FindSelection);
    private static readonly Targets TabTargets = new(FindTabs);

    private static Func<GameInput, bool>? _isBlocked;

    public static void Install(HarmonyLib.Harmony harmony, Func<GameInput, bool> isBlocked)
    {
        _isBlocked = isBlocked;

        foreach ((Type? type, string? method, string? prefix) in Patches)
        {
            GamePatches.Apply(
                harmony,
                typeof(LobbyLock),
                $"Lobby lock {type.Name}.{method}",
                GamePatches.Prefix(type, method, prefix));
        }
    }

    public static void Update(bool isInLobby)
    {
        if (!isInLobby && Dimmed.Count == 0) return;

        try
        {
            if (!isInLobby)
            {
                RestoreAll();
                return;
            }

            if (Refresh.HasElapsed()) FindBlocked();

            foreach (IntPtr key in Dimmed)
            {
                SetAlpha(key, null, DimmedAlpha);
            }
        }
        catch (Exception error)
        {
            Log.Failure("Dimming blocked buttons", error);
        }
    }

    private static void FindBlocked()
    {
        ButtonList? pauseList = Level.PauseList;
        if (pauseList != null) DimAll(pauseList.transform, PauseButtons);

        if (Level.IsInLevel) return;

        GameMenu? menu = Level.Menu;
        if (menu == null) return;

        DimAll(menu.transform, MenuButtons);
        if (menu.m_actionButton != null) Dim(menu.m_actionButton.transform, IsBlocked(GameInput.Accept));

        if (menu.m_backButton != null) Dim(menu.m_backButton.transform, IsBlocked(GameInput.Back));

        if (menu.m_navigation != null) TabTargets.Dim(menu.m_navigation.transform, IsBlocked(GameInput.Tab));

        if (MenuNavigator.FindScreen() is { } screen) SelectionTargets.Dim(screen, IsBlocked(GameInput.Selection));
    }

    private static void FindTabs(Transform navigation, List<Transform> tabs)
    {
        GameMenuNavigation? tabBar = navigation.GetComponent<GameMenuNavigation>();
        Il2CppSystem.Collections.Generic.List<GameMenuNavigationButton>? buttons =
            tabBar != null ? tabBar.m_buttons : null;
        if (buttons == null) return;

        for (var index = 0; index < buttons.Count; index++)
        {
            if (buttons[index] != null) tabs.Add(buttons[index].transform);
        }
    }

    private static void DimAll(Transform root, (GameInput Input, string Path)[] buttons)
    {
        foreach ((GameInput input, string path) in buttons)
        {
            if (root.Find(path) is { } button) Dim(button, IsBlocked(input));
        }
    }

    private static void FindSelection(Transform node, List<Transform> buttons)
    {
        for (var index = 0; index < node.childCount; index++)
        {
            Transform child = node.GetChild(index);
            if (SelectionButtons.Contains(child.name)) buttons.Add(child);
            else FindSelection(child, buttons);
        }
    }

    private static void Dim(Transform button, bool isBlocked)
    {
        IntPtr key = button.Pointer;
        if (Dimmed.Contains(key) == isBlocked) return;

        SetAlpha(key, button, isBlocked ? DimmedAlpha : 1f);
        if (isBlocked) Dimmed.Add(key);
        else Dimmed.Remove(key);
    }

    private static void SetAlpha(IntPtr key, Transform? button, float alpha)
    {
        if (!Graphics.TryGetValue(key, out Graphic[]? graphics))
        {
            if (button == null) return;

            graphics = button.GetComponentsInChildren<Graphic>(true).ToArray();
            Graphics[key] = graphics;
        }

        foreach (Graphic graphic in graphics)
        {
            if (graphic != null) graphic.canvasRenderer.SetAlpha(alpha);
        }
    }

    private static void RestoreAll()
    {
        foreach (IntPtr key in Dimmed)
        {
            SetAlpha(key, null, 1f);
        }

        Dimmed.Clear();
        Graphics.Clear();
        SelectionTargets.Clear();
        TabTargets.Clear();
    }

    private static bool IsBlocked(GameInput input) => _isBlocked?.Invoke(input) == true;

    private static bool BeforeAccept() => IsAllowed(GameInput.Accept);

    private static bool BeforeBack() => IsAllowed(GameInput.Back);

    private static bool BeforeTab() => IsAllowed(GameInput.Tab);

    private static bool BeforeSelection() => IsAllowed(GameInput.Selection);

    private static bool BeforeRestart() => IsAllowed(GameInput.Restart);

    private static bool BeforeRestartCheckpoint() => IsAllowed(GameInput.RestartCheckpoint);

    private static bool IsAllowed(GameInput input)
    {
        try
        {
            return MenuNavigator.IsDriving || _isBlocked?.Invoke(input) != true;
        }
        catch (Exception error)
        {
            Log.Failure("Lobby lock check", error);
            return true;
        }
    }

    private sealed class Targets
    {
        private readonly Action<Transform, List<Transform>> _find;
        private readonly List<Transform> _buttons = new();

        private IntPtr _root;

        public Targets(Action<Transform, List<Transform>> find)
        {
            _find = find;
        }

        public void Dim(Transform root, bool isBlocked)
        {
            if (root.Pointer != _root)
            {
                _root = root.Pointer;
                Release();
                _find(root, _buttons);
            }

            foreach (Transform button in _buttons)
            {
                if (button != null) LobbyLock.Dim(button, isBlocked);
            }
        }

        public void Clear()
        {
            _buttons.Clear();
            _root = IntPtr.Zero;
        }

        private void Release()
        {
            foreach (Transform button in _buttons)
            {
                IntPtr key = button.Pointer;
                if (Dimmed.Remove(key)) SetAlpha(key, null, 1f);
                Graphics.Remove(key);
            }

            _buttons.Clear();
        }
    }
}
