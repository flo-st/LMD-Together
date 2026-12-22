using LmdTogether.Core;
using LmdTogether.Game;

namespace LmdTogether.Multiplayer;

internal sealed class MenuFollower
{
    private const int MaxTabSteps = 12;

    private MenuState _target = MenuState.Closed;
    private MenuStage _selectionStage = MenuStage.Closed;
    private int _selectionSteps;
    private int _selectionLimit;
    private int _tabSteps;
    private bool _isModeChecked;

    public bool IsStuck { get; private set; }

    public void Reset()
    {
        _target = MenuState.Closed;
        _selectionStage = MenuStage.Closed;
        _selectionSteps = 0;
        _tabSteps = 0;
        _isModeChecked = false;
        IsStuck = false;
    }

    public bool Follow(MenuState local, MenuState host)
    {
        MenuState target = host.Stage == MenuStage.Customization ? host with { Stage = MenuStage.Bike } : host;
        MenuTab targetTab = MenuNavigator.TabOf(target.Stage);
        if (targetTab == MenuTab.Other) return false;

        if (target != _target)
        {
            Reset();
            _target = target;
        }

        if (IsStuck || !MenuNavigator.IsTakingInput || local.Stage is MenuStage.Closed or MenuStage.Transition)
        {
            return false;
        }

        if (MenuNavigator.TabOf(local.Stage) != targetTab)
        {
            StepToTab(local, targetTab);
            return false;
        }

        if (targetTab != MenuTab.Mountains) return true;

        if (Order(local.Stage) > Math.Min(Order(target.Stage), Order(FirstUnsettled(local, target))))
        {
            MenuNavigator.PressBack();
            return false;
        }

        if (!IsSelected(local, target))
        {
            if (Order(local.Stage) > Order(_selectionStage))
            {
                _selectionStage = local.Stage;
                _selectionSteps = 0;
                _selectionLimit = MenuNavigator.CountChoices(local.Stage);
            }

            if (++_selectionSteps > _selectionLimit)
            {
                IsStuck = true;
                Log.Warning("Can't follow host, mountain or trail locked");
                return false;
            }

            Select(local, target);
            return false;
        }

        if (local.Stage == MenuStage.Mode) _isModeChecked = true;

        if (Order(local.Stage) < Order(target.Stage))
        {
            MenuNavigator.PressAccept();
            return false;
        }

        return true;
    }

    public static bool IsSamePick(MenuState local, MenuState target) =>
        IsSameMountain(local, target)
        && local.TimeOfDay == target.TimeOfDay
        && IsSameTrail(local, target)
        && (local.Challenge < 0 || target.Challenge < 0 || local.Challenge == target.Challenge);

    private void StepToTab(MenuState local, MenuTab tab)
    {
        if (local.Stage is MenuStage.Route or MenuStage.Mode or MenuStage.Bike or MenuStage.Customization)
        {
            MenuNavigator.PressBack();
            return;
        }

        if (++_tabSteps > MaxTabSteps || !MenuNavigator.StepTowards(tab))
        {
            IsStuck = true;

            Log.Warning($"Can't follow host to {MenuNavigator.TabName(tab)}");
        }
    }

    private MenuStage FirstUnsettled(MenuState local, MenuState target)
    {
        if (!IsSameMountain(local, target) || local.TimeOfDay != target.TimeOfDay) return MenuStage.Mountain;

        if (!IsSameTrail(local, target)) return MenuStage.Route;

        bool isModeUnreadable = local.Challenge < 0 && _isModeChecked;
        bool isModeSettled = target.Challenge < 0 || local.Challenge == target.Challenge || isModeUnreadable;
        return isModeSettled ? MenuStage.Customization : MenuStage.Mode;
    }

    private static bool IsSelected(MenuState local, MenuState target) => local.Stage switch
    {
        MenuStage.Mountain => IsSameMountain(local, target) && local.TimeOfDay == target.TimeOfDay,
        MenuStage.Route => IsSameMountain(local, target) && IsSameTrail(local, target),
        MenuStage.Mode => target.Challenge < 0 || local.Challenge == target.Challenge,
        _ => true,
    };

    private static bool IsSameMountain(MenuState local, MenuState target) =>
        local.MountainId.Length > 0 && target.MountainId.Length > 0
            ? local.MountainId == target.MountainId
            : local.Mountain == target.Mountain;

    private static bool IsSameTrail(MenuState local, MenuState target) =>
        local.TrailId.Length > 0 && target.TrailId.Length > 0
            ? local.TrailId == target.TrailId
            : local.Route == target.Route;

    private void Select(MenuState local, MenuState target)
    {
        switch (local.Stage)
        {
            case MenuStage.Mountain when !IsSameMountain(local, target):
                MenuNavigator.StepMountain(isForward: target.Mountain > local.Mountain);
                break;
            case MenuStage.Mountain:
                MenuNavigator.ToggleTimeOfDay();
                break;
            case MenuStage.Route when !IsSameMountain(local, target):
                MenuNavigator.PressBack();
                break;
            case MenuStage.Route:
                MenuNavigator.StepRoute(isForward: target.Route > local.Route);
                break;
            case MenuStage.Mode when local.Challenge >= 0:
                MenuNavigator.StepChallenge(isForward: target.Challenge > local.Challenge);
                break;
        }
    }

    private static int Order(MenuStage stage) => stage switch
    {
        MenuStage.Mountain => 0,
        MenuStage.Route => 1,
        MenuStage.Mode => 2,
        MenuStage.Bike => 3,
        MenuStage.Customization => 4,
        _ => -1,
    };
}
