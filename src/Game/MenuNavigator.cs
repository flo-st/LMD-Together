using Il2CppGoogle2u;
using Il2CppMegagon.Downhill;
using Il2CppMegagon.Downhill.Managers;
using Il2CppMegagon.Downhill.Progression;
using Il2CppMegagon.Downhill.Scoring;
using Il2CppMegagon.Downhill.UI.Screens;
using LmdTogether.Core;
using LmdTogether.Network;
using UnityEngine;
using MenuScreens = Il2CppSystem.Collections.Generic.List<Il2CppMegagon.Downhill.UI.Screens.GameMenuScreenBase>;
using Object = UnityEngine.Object;

namespace LmdTogether.Game;

internal enum MenuStage : byte
{
    Closed,
    Transition,
    Mountain,
    Route,
    Mode,
    Bike,
    Customization,
    Other,
    DailyRides,
    CustomRides,
    OtherTab,
}

internal enum MenuTab : byte
{
    Other,
    Mountains,
    DailyRides,
    CustomRides,
}

internal readonly record struct MenuState(
    MenuStage Stage,
    int Mountain,
    string MountainId,
    int Route,
    string TrailId,
    int TimeOfDay,
    int GameMode,
    int Challenge,
    int Category)
{
    public static readonly MenuState Closed = new(MenuStage.Closed, -1, string.Empty, -1, string.Empty, -1, -1, -1, -1);

    public string MountainTimeKey => Unlocks.MountainKey(MountainId, TimeOfDay);
    public string TrailKey => Unlocks.TrailKey(TrailId, TimeOfDay);
    public string ModeKey => Category >= 0 ? Unlocks.ModeKey(TrailId, TimeOfDay, Category) : string.Empty;

    public static MenuState Read(ref PacketReader packet) => new(
        packet.ReadEnum<MenuStage>(),
        packet.ReadInt16(),
        packet.ReadString(),
        packet.ReadInt16(),
        packet.ReadString(),
        packet.ReadInt16(),
        packet.ReadInt16(),
        packet.ReadInt16(),
        packet.ReadInt16());

    public void Write(ref PacketWriter packet)
    {
        packet.WriteByte((byte) Stage);
        packet.WriteInt16(Mountain);
        packet.WriteString(MountainId);
        packet.WriteInt16(Route);
        packet.WriteString(TrailId);
        packet.WriteInt16(TimeOfDay);
        packet.WriteInt16(GameMode);
        packet.WriteInt16(Challenge);
        packet.WriteInt16(Category);
    }
}

internal static class MenuNavigator
{
    private const float GameTextRefreshSeconds = 2f;

    private static readonly Interval GameTextRefresh = new(GameTextRefreshSeconds);
    private static readonly Dictionary<LocalizationTable.rowIds, string> GameTexts = new();

    private static ModeSelectionScreen? _modeScreen;
    private static int _category = -1;

    public static int LastCategory => _category;

    public static int CurrentGameMode => TryRead(ReadGameMode);

    public static string DailyRideCode => Safe.Read(ReadDailyRideCode, string.Empty);

    public static bool IsDriving { get; private set; }
    public static bool IsTakingInput => Level.Menu is { } menu && menu.m_lockingElements is { Count: 0 };

    public static bool IsMainPage
    {
        get
        {
            GameMenu? menu = Level.Menu;

            if (menu == null || !IsTabRoot(ReadStage(menu))) return false;

            GameMenuSubMenu? subMenu = menu.prop_GameMenuSubMenu_0;
            GameMenuScreenBase? current = subMenu != null ? subMenu.m_currentScreen : null;
            MenuScreens? screens = subMenu != null ? subMenu.field_Private_List_1_GameMenuScreenBase_0 : null;
            return current != null && screens != null && screens.Count > 0 && screens[0] != null &&
                   screens[0].Pointer == current.Pointer;
        }
    }

    public static void Install(HarmonyLib.Harmony harmony) => GamePatches.Apply(harmony, typeof(MenuNavigator),
        "Mode on accept", GamePatches.Prefix(typeof(GameMenu), nameof(GameMenu.OnActionButton), nameof(BeforeAccept)));

    public static (string MountainId, int TimeOfDay) ReadCamp() => ReadStage() == MenuStage.Closed
        ? (string.Empty, -1)
        : (Unlocks.CurrentMountainId, TryRead(() => (int) MountainManager.prop_EnumPublicSealedva5v2_0));

    public static MenuStage ReadStage()
    {
        GameMenu? menu = Level.Menu;
        return menu != null ? ReadStage(menu) : MenuStage.Closed;
    }

    public static MenuState Read()
    {
        MenuStage stage = ReadStage();
        if (stage == MenuStage.Closed) return MenuState.Closed;

        return new MenuState(
            stage,
            Mountain: TryRead(() => MountainManager.prop_Int32_0),
            MountainId: Unlocks.CurrentMountainId,
            Route: stage == MenuStage.Route ? ShownRoute() : TryRead(() => MountainManager.prop_Int32_1),
            TrailId: stage == MenuStage.Route ? ShownTrailId() : Unlocks.CurrentTrailId,
            TimeOfDay: TryRead(() => (int) MountainManager.prop_EnumPublicSealedva5v2_0),
            GameMode: CurrentGameMode,
            Challenge: stage is MenuStage.Mode or MenuStage.Bike or MenuStage.Customization
                ? TryRead(ReadChallenge)
                : -1,
            Category: ReadCategory(stage));
    }

    public static int CountChoices(MenuStage stage) => stage switch
    {
        MenuStage.Mountain => Unlocks.MountainCount,
        MenuStage.Route => Unlocks.TrailCount,
        MenuStage.Mode => TryRead(CountModes),
        _ => 0,
    };

    public static void PressAccept() => DriveMenu(menu => menu.OnActionButton());

    public static void PressBack() => DriveMenu(menu => menu.OnBackButton());

    public static void StepMountain(bool isForward) => Drive<MountainSelectionScreen>(screen =>
    {
        if (isForward) screen.ShowNextMountain();
        else screen.ShowPreviousMountain();
    });

    public static void ToggleTimeOfDay() => Drive<MountainSelectionScreen>(screen => screen.ToggleTimeOfDay());

    public static void StepRoute(bool isForward) => Drive<RouteSelectionScreen>(screen =>
    {
        if (isForward) screen.SetNextRoute();
        else screen.SetPreviousRoute();
    });

    public static void StepChallenge(bool isForward) => Drive<ModeSelectionScreen>(screen =>
    {
        if (isForward) screen.SetNextCategory();
        else screen.SetPreviousCategory();
    });

    public static bool IsChallenge(int index, int count) => index >= 0 && index < count;

    public static bool IsBikePage(MenuStage stage) => stage is MenuStage.Bike or MenuStage.Customization;

    public static bool IsMountainPick(MenuStage stage) =>
        stage is MenuStage.Mountain or MenuStage.Route or MenuStage.Mode;

    public static bool IsActivityScreen(MenuStage stage) =>
        stage is MenuStage.Mountain or MenuStage.DailyRides or MenuStage.CustomRides;

    public static bool IsAtRide(MenuStage local, MenuStage ride) => ride is MenuStage.Bike or MenuStage.Customization
        ? local is MenuStage.Bike or MenuStage.Customization or MenuStage.Other
        : local == ride;

    public static MenuTab TabOf(MenuStage stage) => stage switch
    {
        MenuStage.Mountain or MenuStage.Route or MenuStage.Mode or MenuStage.Bike or MenuStage.Customization =>
            MenuTab.Mountains,
        MenuStage.DailyRides => MenuTab.DailyRides,
        MenuStage.CustomRides => MenuTab.CustomRides,
        _ => MenuTab.Other,
    };

    public static string RideCodeFor(MenuStage stage) => stage switch
    {
        MenuStage.CustomRides => CustomRidesBridge.CurrentRideCode,
        MenuStage.DailyRides => DailyRideCode,
        _ => string.Empty,
    };

    public static string PageName(MenuStage stage) => stage switch
    {
        MenuStage.Mountain => ReadGameText(LocalizationTable.rowIds.GAMEMENU_HEADER_MOUNTAINS, "Mountains"),
        MenuStage.Route => ReadGameText(LocalizationTable.rowIds.GAMEMENU_HEADER_ROUTESELECTION, "Trails"),
        MenuStage.Mode => ReadGameText(LocalizationTable.rowIds.MODESELECTION_HEADER, "Challenges"),
        MenuStage.Bike or MenuStage.Customization =>
            ReadGameText(LocalizationTable.rowIds.GAMEMENU_HEADER_BIKE, "Bikes"),
        MenuStage.DailyRides => ReadGameText(LocalizationTable.rowIds.DAILYCHALLENGESMENU_HEADER, "Daily Ride"),
        MenuStage.CustomRides => "Custom Rides",
        _ => "Menu",
    };

    public static string TabName(MenuTab tab) => tab switch
    {
        MenuTab.Mountains => "Mountains",
        MenuTab.DailyRides => "Daily Rides",
        MenuTab.CustomRides => "Custom Rides",
        _ => "another tab",
    };

    public static bool StepTowards(MenuTab tab)
    {
        GameMenu? menu = Level.Menu;
        if (menu == null) return false;

        Il2CppSystem.Collections.Generic.List<GameMenuSubMenu>? menus = menu.field_Private_List_1_GameMenuSubMenu_0;
        GameMenuSubMenu? current = menu.prop_GameMenuSubMenu_0;
        if (menus == null || current == null) return false;

        int from = -1;
        int to = -1;

        for (var index = 0; index < menus.Count; index++)
        {
            GameMenuSubMenu subMenu = menus[index];
            if (subMenu == null) continue;

            if (subMenu.Pointer == current.Pointer) from = index;

            if (to < 0 && TabOf(subMenu) == tab) to = index;
        }

        if (from < 0 || to < 0) return false;

        if (from == to) return true;

        if (to > from) Press(menu, shown => shown.OnNextMenuButton());
        else Press(menu, shown => shown.OnPreviousMenuButton());

        return true;
    }

    public static void StartLevel()
    {
        if (ReadStage() == MenuStage.Bike) PressAccept();
    }

    public static Transform? FindScreen()
    {
        GameMenu? menu = Level.Menu;
        GameMenuSubMenu? subMenu = menu != null ? menu.prop_GameMenuSubMenu_0 : null;
        GameMenuScreenBase? screen = subMenu != null ? subMenu.prop_GameMenuScreenBase_0 : null;
        return screen != null ? screen.transform : null;
    }

    private static bool IsTabRoot(MenuStage stage) =>
        stage is MenuStage.Mountain or MenuStage.DailyRides or MenuStage.CustomRides or MenuStage.OtherTab;

    private static string ShownTrailId()
    {
        int index = ShownRoute();
        string shown = index >= 0 ? Unlocks.TrailIdAt(index) : string.Empty;
        return shown.Length > 0 ? shown : Unlocks.CurrentTrailId;
    }

    private static int ShownRoute()
    {
        RouteSelectionScreen? screen = ShownPage<RouteSelectionScreen>();
        return screen != null ? screen.field_Private_Int32_0 : TryRead(() => MountainManager.prop_Int32_1);
    }

    private static ModeSelectionScreen? FindModeScreen()
    {
        if (_modeScreen == null) _modeScreen = Level.FindInScene<ModeSelectionScreen>();
        return _modeScreen;
    }

    private static MenuStage ReadStage(GameMenu menu)
    {
        GameMenuSubMenu? subMenu = menu.prop_GameMenuSubMenu_0;
        GameMenuScreenBase? screen = subMenu != null ? subMenu.prop_GameMenuScreenBase_0 : null;
        return subMenu != null && screen != null ? FindStage(subMenu, screen) : MenuStage.Transition;
    }

    private static MenuStage FindStage(GameMenuSubMenu subMenu, GameMenuScreenBase screen) => TabOf(subMenu) switch
    {
        MenuTab.DailyRides => MenuStage.DailyRides,
        MenuTab.CustomRides => MenuStage.CustomRides,
        MenuTab.Mountains => StageOf(screen),
        _ => MenuStage.OtherTab,
    };

    private static MenuTab TabOf(GameMenuSubMenu subMenu)
    {
        if (subMenu.name.StartsWith(CustomRidesBridge.MenuName, StringComparison.Ordinal)) return MenuTab.CustomRides;

        if (subMenu.TryCast<DailyChallengesMenu>() != null) return MenuTab.DailyRides;

        bool isMountains = subMenu.TryCast<MountainMenu>() != null || subMenu.TryCast<RouteSelectionMenu>() != null ||
                           subMenu.TryCast<BikeMenu>() != null;
        return isMountains ? MenuTab.Mountains : MenuTab.Other;
    }

    private static MenuStage StageOf(GameMenuScreenBase screen) => screen switch
    {
        _ when screen.TryCast<MountainSelectionScreen>() != null => MenuStage.Mountain,
        _ when screen.TryCast<RouteSelectionScreen>() != null => MenuStage.Route,
        _ when screen.TryCast<ModeSelectionScreen>() != null => MenuStage.Mode,
        _ when screen.TryCast<BikeSelectionScreen>() != null => MenuStage.Bike,
        _ when screen.TryCast<CustomizationMenu>() != null => MenuStage.Customization,
        _ => MenuStage.Other,
    };

    private static void BeforeAccept()
    {
        if (ReadStage() == MenuStage.Mode) _category = TryRead(ReadShownCategory);
    }

    private static int ReadCategory(MenuStage stage)
    {
        if (stage == MenuStage.Mode) _category = TryRead(ReadShownCategory);

        if (stage is MenuStage.Mountain or MenuStage.Route or MenuStage.DailyRides or MenuStage.CustomRides)
        {
            _category = -1;
        }

        return stage is MenuStage.Mode or MenuStage.Bike or MenuStage.Customization ? _category : -1;
    }

    private static int ReadShownCategory()
    {
        ModeSelectionScreen? screen = FindModeScreen();
        if (screen == null) return -1;

        Il2CppSystem.Collections.Generic.List<Condition.EnumNPublicSealedva6vUnique>? categories =
            screen.field_Private_List_1_EnumNPublicSealedva6vUnique_0;
        int index = screen.field_Private_Int32_0;
        return categories != null && index >= 0 && index < categories.Count ? Convert.ToInt32(categories[index]) : -1;
    }

    private static int CountModes()
    {
        ModeSelectionScreen? screen = FindModeScreen();
        return screen != null ? screen.field_Private_List_1_EnumNPublicSealedva6vUnique_0?.Count ?? -1 : -1;
    }

    private static int ReadGameMode()
    {
        GameMode? mode = MountainManager.prop_GameMode_0;
        return mode != null ? mode.ID : -1;
    }

    private static string? ReadDailyRideCode()
    {
        RandomChallengeManager? daily = Manager<RandomChallengeManager>.prop_T_0;
        return daily != null ? daily.field_Private_String_0 : null;
    }

    private static int ReadChallenge()
    {
        ModeSelectionScreen? screen = FindModeScreen();
        int challenge = screen != null ? screen.field_Private_Int32_0 : -1;
        return IsChallenge(challenge, CountModes()) ? challenge : -1;
    }

    private static void DriveMenu(Action<GameMenu> press)
    {
        GameMenu? menu = Level.Menu;
        if (menu != null) Press(menu, press);
    }

    private static void Drive<TScreen>(Action<TScreen> press) where TScreen : GameMenuScreenBase
    {
        TScreen? screen = ShownPage<TScreen>();
        if (screen != null) Press(screen, press);
    }

    private static TScreen? ShownPage<TScreen>() where TScreen : GameMenuScreenBase
    {
        GameMenu? menu = Level.Menu;
        GameMenuSubMenu? subMenu = menu != null ? menu.prop_GameMenuSubMenu_0 : null;
        GameMenuScreenBase? shown = subMenu != null ? subMenu.prop_GameMenuScreenBase_0 : null;
        return shown != null ? shown.TryCast<TScreen>() : null;
    }

    private static void Press<TTarget>(TTarget target, Action<TTarget> press) where TTarget : Object
    {
        IsDriving = true;

        try
        {
            press(target);
        }
        catch (Exception error)
        {
            Log.Warning($"{typeof(TTarget).Name} failed ({error.GetBaseException().Message})");
        }
        finally
        {
            IsDriving = false;
        }
    }

    private static string ReadGameText(LocalizationTable.rowIds id, string fallback)
    {
        if (GameTextRefresh.HasElapsed()) GameTexts.Clear();

        if (GameTexts.TryGetValue(id, out string? text)) return text;

        text = Safe.Read(() => LocalizationManager.Method_Public_Static_String_rowIds_0(id), fallback);
        if (string.IsNullOrWhiteSpace(text)) text = fallback;

        GameTexts[id] = text;
        return text;
    }

    private static int TryRead(Func<int> read) => Safe.Read(read, -1);
}
