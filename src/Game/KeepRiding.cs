using HarmonyLib;
using Il2CppMegagon.Downhill;
using Il2CppMegagon.Downhill.UI.Screens;
using Il2CppMegagon.Downhill.Vehicle;
using Il2CppMegagon.Downhill.Vehicle.Controller;
using Il2CppMegagon.Framework;
using LmdTogether.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace LmdTogether.Game;

internal static class KeepRiding
{
    private const float HeldCrashTimeoutSeconds = 0.5f;
    private const int MaxHeldCrashes = 8;
    private const float BackOutStepSeconds = 0.05f;
    private const float BackPressWaitSeconds = 0.6f;

    private static readonly List<Action> HeldCrashes = new();

    private static Func<bool>? _isInLobby;
    private static MenuStep _menu;
    private static bool _isOpening;
    private static bool _isReplaying;
    private static bool _isBackingOut;
    private static float _nextBackOutAt;
    private static float _backPressedAt = float.MinValue;
    private static float _menuClosedAt = -1f;
    private static byte _respawnsAtOpen;

    private static bool IsKeptRunning => _menu is MenuStep.KeptRunning or MenuStep.CloseRequested;
    public static bool IsMenuShown { get; private set; }

    public static void Install(HarmonyLib.Harmony harmony, Func<bool> isInLobby)
    {
        _isInLobby = isInLobby;

        GamePatches.Apply(harmony, typeof(KeepRiding), "Keep riding while paused",
            new GamePatch(
                AccessTools.Method(typeof(PlayManager), nameof(PlayManager.Method_Private_Void_PDM_14)),
                nameof(BeforeMenuOpens),
                nameof(AfterMenuOpens)),
            GamePatches.Postfix(
                typeof(PlayManager),
                nameof(PlayManager.Method_Private_Void_PDM_22),
                nameof(AfterMenuCloses)),
            GamePatches.Prefix(typeof(PauseScreen), nameof(PauseScreen.OnContinue), nameof(BeforeContinue)),
            GamePatches.Prefix(typeof(GameTime), nameof(GameTime.Method_Public_Static_Void_2), nameof(BeforePause)),
            GamePatches.Prefix(
                typeof(BikeLocomotion),
                nameof(BikeLocomotion.Method_Private_Void_CrashReason_0),
                nameof(BeforeCrash)),
            GamePatches.Prefix(
                typeof(BikeLocomotion),
                nameof(BikeLocomotion.Method_Private_Void_CrashReason_Boolean_0),
                nameof(BeforeCrashWithFlag)));
    }

    public static void Reset()
    {
        IsMenuShown = false;
        _menu = MenuStep.Normal;
        _isOpening = false;
        _menuClosedAt = -1f;
        _isBackingOut = false;

        HeldCrashes.Clear();
    }

    public static void Update()
    {
        if (IsMenuShown && Level.State == LevelState.Starting) IsMenuShown = false;

        bool hasRestarted = Level.Respawns != _respawnsAtOpen && !Level.IsPauseOpen;
        if ((IsMenuShown || IsKeptRunning) && hasRestarted) ForgetMenu();

        if (_isBackingOut) BackOut();

        if (_menu != MenuStep.Closing && HeldCrashes.Count == 0 && _menuClosedAt < 0f) return;

        bool isPauseOpen = Level.IsPauseOpen;
        if (_menu == MenuStep.Closing && !isPauseOpen) _menu = MenuStep.Normal;

        if (isPauseOpen) _menuClosedAt = -1f;

        if (HeldCrashes.Count == 0 || isPauseOpen || IsKeptRunning) return;

        if (_menuClosedAt < 0f) _menuClosedAt = Time.unscaledTime;

        if (Time.unscaledTime - _menuClosedAt >= HeldCrashTimeoutSeconds) ReplayCrash();
    }

    private static bool BeforeMenuOpens()
    {
        if (_menu == MenuStep.Closing && Level.IsPauseOpen) return false;

        _menu = IsKeptRunning ? MenuStep.KeptRunning : MenuStep.Normal;
        _isOpening = true;
        IsMenuShown = true;
        _respawnsAtOpen = Level.Respawns;
        return true;
    }

    private static void AfterMenuOpens() => _isOpening = false;

    private static void BeforeContinue()
    {
        if (_menu == MenuStep.KeptRunning) _menu = MenuStep.CloseRequested;
    }

    private static void AfterMenuCloses()
    {
        IsMenuShown = false;
        _menu = IsKeptRunning ? MenuStep.Closing : MenuStep.Normal;
        ReplayCrash();
    }

    private static void ReplayCrash()
    {
        if (HeldCrashes.Count == 0) return;

        Action[] crashes = HeldCrashes.ToArray();
        HeldCrashes.Clear();

        _menuClosedAt = -1f;

        _isReplaying = true;

        try
        {
            foreach (Action crash in crashes)
            {
                crash();
            }
        }
        finally
        {
            _isReplaying = false;
        }
    }

    private static bool BeforePause()
    {
        if (!_isOpening || Level.State != LevelState.Riding || _isInLobby?.Invoke() != true) return true;

        _menu = MenuStep.KeptRunning;

        return false;
    }

    private static bool BeforeCrash(BikeLocomotion __instance, CrashReason __0) =>
        !TryHoldCrash(() => __instance.Method_Private_Void_CrashReason_0(__0));

    private static bool BeforeCrashWithFlag(BikeLocomotion __instance, CrashReason __0, bool __1) =>
        !TryHoldCrash(() => __instance.Method_Private_Void_CrashReason_Boolean_0(__0, __1));

    private static bool TryHoldCrash(Action crash)
    {
        if (_isReplaying || !IsKeptRunning) return false;

        if (HeldCrashes.Count >= MaxHeldCrashes) return true;

        HeldCrashes.Add(crash);
        if (HeldCrashes.Count > 1) return true;

        if (_menu == MenuStep.CloseRequested) return true;

        if (!IsOnMainPage())
        {
            _isBackingOut = true;
            return true;
        }

        Level.ClosePause();
        return true;
    }

    private static void BackOut()
    {
        if (Time.unscaledTime < _nextBackOutAt) return;

        _nextBackOutAt = Time.unscaledTime + BackOutStepSeconds;

        if (!IsKeptRunning)
        {
            _isBackingOut = false;
            return;
        }

        SettingsScreen? settings = Level.ShownScreen<SettingsScreen>();
        TutorialScreen? controls = Level.ShownScreen<TutorialScreen>();

        if (controls != null)
        {
            if (controls.m_lockingElements is { Count: 0 }) controls.OnCloseTutorial();

            return;
        }

        if (settings != null)
        {
            if (Time.unscaledTime < _backPressedAt + BackPressWaitSeconds) return;

            _backPressedAt = Time.unscaledTime;
            settings.OnButton_Back();
            return;
        }

        if (FindMainPage() == null) return;

        _isBackingOut = false;

        Level.ClosePause();
    }

    private static void ForgetMenu()
    {
        IsMenuShown = false;
        _menu = MenuStep.Normal;
        _isBackingOut = false;
    }

    private static Transform? FindMainPage()
    {
        ButtonList? mainPage = Level.PauseList;
        return mainPage != null && mainPage.gameObject.activeInHierarchy ? mainPage.transform : null;
    }

    private static bool IsOnMainPage()
    {
        if (FindMainPage() is not { } mainPage) return false;

        GameObject? selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        return selected == null || selected.transform.IsChildOf(mainPage);
    }

    private enum MenuStep
    {
        Normal,
        KeptRunning,
        CloseRequested,
        Closing,
    }
}
