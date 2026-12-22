using LmdTogether.Config;
using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Network;
using LmdTogether.Views;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Multiplayer;

internal sealed partial class LobbyCoordinator
{
    private const float TickSeconds = 0.2f;
    private const float HeartbeatSeconds = 1f;
    private const float MenuSettleSeconds = 1.5f;
    private const float HandOverRetrySeconds = 5f;
    private const int NightTime = 2;

    private readonly MenuFollower _follower = new();
    private readonly TogetherSettings _settings;
    private readonly Action<SteamId> _handOver;
    private readonly Interval _tick = new(TickSeconds);
    private readonly HashSet<SteamId> _members = new();
    private readonly Dictionary<SteamId, int> _wins = new();
    private readonly List<SteamId> _rosterIds = new();
    private readonly HashSet<SteamId> _ridersInMenu = new();

    private RiderConnection? _session;
    private SteamId _localId;
    private LobbyPhase _phase;
    private int _round;
    private ReadyState _ready;
    private RideStart? _start;
    private bool _isInLobbyRide;
    private MenuState _menu = MenuState.Closed;
    private MenuState _hostMenu = MenuState.Closed;
    private string _activityCode = string.Empty;
    private uint _ride;
    private RosterEntry[] _roster = Array.Empty<RosterEntry>();
    private string[] _lockedContent = Array.Empty<string>();
    private float _menuShownSince = float.PositiveInfinity;

    public LobbyCoordinator(TogetherSettings settings, Action<SteamId> handOver)
    {
        _settings = settings;
        _handOver = handOver;
        _byHostThenName = CompareHostThenName;
    }

    public bool IsHost => _session is { IsHost: true };
    public IReadOnlyList<SteamId> RosterIds => _rosterIds;
    public bool IsSpectator { get; private set; }
    public bool IsPanelShown => _menu.Stage != MenuStage.Closed && !IsStarting;

    public bool IsPanelCompact =>
        _menu.Stage is MenuStage.DailyRides or MenuStage.OtherTab or MenuStage.Customization ||
        CustomRidesBridge.IsPlaylistsPageOpen;

    private bool HasLobbyState => _roster.Length > 0;
    private bool IsStarting => _start is not null;
    private bool IsReady => _ready == ReadyState.Ready;
    private bool IsHostOnRideTab => IsOnRideTab(_phase, _hostMenu.Stage);
    private string ReadyKey => GameKeys.DescribeKey(_settings.ReadyKey, _settings.ReadyControllerKey);
    private string ReadyClickKey => GameKeys.DescribeClickKey(_settings.ReadyKey, _settings.ReadyControllerKey);

    private bool IsHostDailyDifferent =>
        _hostMenu.Stage == MenuStage.DailyRides && _activityCode.Length > 0 &&
        MenuNavigator.DailyRideCode is { Length: > 0 } own && own != _activityCode;

    private RiderIssue LocalIssue
    {
        get
        {
            if (IsHost) return RiderIssue.None;

            if (_follower.IsStuck) return RiderIssue.CantReachPage;

            return IsHostDailyDifferent ? RiderIssue.OtherDailyRide : RiderIssue.None;
        }
    }

    public static bool IsAtHostSpot(MenuState local, MenuState host) => MenuNavigator.IsBikePage(host.Stage)
        ? MenuNavigator.IsBikePage(local.Stage) && MenuFollower.IsSamePick(local, host)
        : host.Stage is MenuStage.DailyRides or MenuStage.CustomRides && local.Stage == host.Stage;

    public static ReadyState ReadyAfterMoving(ReadyState ready, bool isAtHostSpot, bool isHostOnBike) => ready switch
    {
        ReadyState.Following when isAtHostSpot => isHostOnBike ? ReadyState.Arrived : ReadyState.Ready,
        ReadyState.Arrived or ReadyState.Ready when !isAtHostSpot => ReadyState.Following,
        _ => ready,
    };

    public static ReadyState ReadyAfterPressing(ReadyState ready, bool isAtHostSpot, bool isHostOnBike) => ready switch
    {
        ReadyState.NotReady or ReadyState.Arrived => isAtHostSpot ? ReadyState.Ready : ReadyState.Following,
        ReadyState.Ready when isHostOnBike && isAtHostSpot => ReadyState.Arrived,
        _ => ReadyState.NotReady,
    };

    public static bool IsOnRideTab(LobbyPhase phase, MenuStage hostStage) =>
        phase == LobbyPhase.Gathering && hostStage is MenuStage.DailyRides or MenuStage.CustomRides;

    public static bool CanReady(
        LobbyPhase phase,
        bool isHost,
        MenuState local,
        MenuState host,
        ReadyState ready,
        bool isHostDailyDifferent) => phase switch
        {
            _ when local.Stage == MenuStage.Closed => false,
            LobbyPhase.Riding when isHost => false,
            LobbyPhase.Riding when !MenuNavigator.IsAtRide(local.Stage, host.Stage) => false,
            _ when isHost => !IsOnRideTab(phase, host.Stage) && local.Stage == MenuStage.Bike,
            _ when local.Stage == MenuStage.Customization && IsAtHostSpot(local, host) => false,
            _ => ready != ReadyState.NotReady || !isHostDailyDifferent,
        };

    public static bool IsClientInputBlocked(
        GameInput input,
        MenuStage stage,
        LobbyPhase phase,
        ReadyState ready,
        bool canFollow)
    {
        if (input == GameInput.Accept && stage == MenuStage.Bike) return true;

        if (phase == LobbyPhase.Riding)
        {
            return canFollow && stage switch
            {
                MenuStage.Bike => input == GameInput.Back,
                MenuStage.Customization or MenuStage.Other or MenuStage.OtherTab => false,
                _ => true,
            };
        }

        return ready switch
        {
            ReadyState.Following or ReadyState.Ready => true,
            ReadyState.Arrived => input == GameInput.Back && stage == MenuStage.Bike,
            _ => input == GameInput.Accept && stage == MenuStage.DailyRides,
        };
    }

    public static bool LeavesLobbyOnLevelExit(bool wasLobbyRide, LobbyPhase phase, bool isLeavingWithLobby) =>
        wasLobbyRide && phase == LobbyPhase.Riding && !isLeavingWithLobby;

    public static LevelStep LevelStepFor(LobbyPhase phase, uint ride, uint levelRide, bool isInLobbyRide) =>
        phase switch
        {
            _ when isInLobbyRide => LevelStep.Wait,
            LobbyPhase.Gathering => LevelStep.Leave,
            _ when ride == 0 || levelRide == 0 => LevelStep.Wait,
            _ when ride == levelRide => LevelStep.InRide,
            _ => LevelStep.Leave,
        };

    public void Attach(RiderConnection session, SteamId localId, IEnumerable<SteamId> members)
    {
        Reset(keepsRide: true);

        _session = session;
        _localId = localId;

        _members.UnionWith(members);
        _members.Add(localId);
    }

    public void Detach() => Reset(keepsRide: false);

    public void Forget()
    {
        _wins.Clear();
        IsSpectator = false;
    }

    public void AddMember(SteamId id) => _members.Add(id);

    public void RemoveMember(SteamId id)
    {
        _members.Remove(id);
        _readiness.Remove(id);
        _lockedByRider.Remove(id);
    }

    public void RemoveReadiness(SteamId id) => _readiness.Remove(id);

    public bool IsInRoster(SteamId rider) => _rosterIds.Contains(rider);

    public bool IsRiderInMenu(SteamId rider) => _ridersInMenu.Contains(rider);

    public void Receive(SteamId sender, PacketType type, PacketReader packet)
    {
        if (_session is not { } session) return;

        if (session.IsHost) ReceiveAsHost(sender, type, packet);
        else ReceiveAsClient(type, packet);
    }

    public void Update()
    {
        if (_session is not { } session || !_tick.HasElapsed()) return;

        _menu = MenuNavigator.Read();

        UpdateMenuNotification();
        if (session.IsHost) UpdateHost(session);
        else UpdateClient(session);

        ContinueLoading();
        RefreshPanel(session);
    }

    public void ToggleReady()
    {
        if (_session is not { } session)
        {
            Log.Info("No lobby");
            return;
        }

        _menu = MenuNavigator.Read();

        if (!CanReady(session)) return;

        if (_phase == LobbyPhase.Riding)
        {
            JoinRide();
            return;
        }

        ReadyState hostNext = IsReady ? ReadyState.NotReady : ReadyState.Ready;
        ReadyState next = session.IsHost
            ? hostNext
            : ReadyAfterPressing(_ready, IsAtHostSpot(_menu, _hostMenu), MenuNavigator.IsBikePage(_hostMenu.Stage));
        SetReady(next);
        Ui.PlaySelectSound();
    }

    public void SetSpectator(bool isSpectator)
    {
        if (IsSpectator == isSpectator) return;

        IsSpectator = isSpectator;
        Log.Info(isSpectator ? "Spectating" : "Riding");
        SetReady(ReadyState.NotReady);
    }

    public void OnLevelEntered()
    {
        _isLeavingWithLobby = false;

        if (_start is not { Step: RideStep.Following or RideStep.Loading }) return;

        _start = null;
        _isInLobbyRide = _phase == LobbyPhase.Riding;
        if (_isInLobbyRide) return;

        LeaveLevelWithLobby("Lobby wasn't riding when level started");
        Notifications.ShowInMenu("The lobby left the level");
    }

    public bool OnLevelExited(IReadOnlyList<RaceStanding> standings)
    {
        bool wasLobbyRide = _isInLobbyRide;
        bool isLeavingWithLobby = _isLeavingWithLobby;
        _isInLobbyRide = false;
        _isLeavingWithLobby = false;
        if (_session is not { } session) return false;

        if (!session.IsHost) return LeavesLobbyOnLevelExit(wasLobbyRide, _phase, isLeavingWithLobby);

        EndHostRide(session, wasLobbyRide, standings);
        return false;
    }

    public void OnLevelLoading()
    {
        if (_session is not { } session || IsStarting) return;

        if (session.IsHost && MenuNavigator.Read() is { Stage: MenuStage.DailyRides or MenuStage.CustomRides } menu)
        {
            _hostMenu = menu;
        }

        if (session.IsHost && IsHostOnRideTab)
        {
            AnnounceStart(session, new StartMessage(_hostMenu.Stage, MenuNavigator.RideCodeFor(_hostMenu.Stage)));
        }
        else
        {
            Log.Warning("Level started outside lobby flow");
        }
    }

    public bool CanStartCustomRide()
    {
        if (_session is not { } session) return true;

        if (session.IsHost) return CustomRidesBridge.IsPlaylistRunning || CanHostStart(MenuStage.CustomRides);

        Log.Info("Host starts level");
        return false;
    }

    public bool CanStartPlaylist()
    {
        if (_session is not { } session) return true;

        if (session.IsHost) return CanHostStart(MenuStage.CustomRides);

        Log.Info("Host starts playlist");
        return false;
    }

    public bool IsInputBlocked(GameInput input)
    {
        if (_session is null) return false;

        MenuStage stage = MenuNavigator.ReadStage();
        if (_session.IsHost) return IsHostInputBlocked(input, stage);

        bool canFollow = !_follower.IsStuck && _lockedRide.Length == 0;
        return IsClientInputBlocked(input, stage, _phase, _ready, canFollow);
    }

    private void Reset(bool keepsRide)
    {
        _session = null;

        _members.Clear();
        Card = null;
        _follower.Reset();

        _round = 0;
        _ready = ReadyState.NotReady;
        _ride = 0;
        _roster = Array.Empty<RosterEntry>();
        _rosterIds.Clear();
        _ridersInMenu.Clear();

        ResetHost();
        ResetClient(keepsRide);
        if (!keepsRide || _start is not { Step: RideStep.Loading }) _start = null;

        if (!keepsRide) _isInLobbyRide = false;

        if (keepsRide && _phase == LobbyPhase.Riding) return;

        _phase = LobbyPhase.Gathering;
        _hostMenu = MenuState.Closed;
        _activityCode = string.Empty;
    }

    private bool CanReady(RiderConnection session) =>
        CanReady(_phase, session.IsHost, _menu, _hostMenu, _ready, IsHostDailyDifferent);

    private string DescribeState() =>
        $"lobby {_phase}, start {_start?.Step.ToString() ?? "none"}, host on {_hostMenu.Stage}, level {Level.State}";

    private void LeaveLevelWithLobby(string reason)
    {
        if (_isLeavingWithLobby) return;

        Log.Info($"{reason} ({DescribeState()})");

        _isLeavingWithLobby = true;

        Level.BackToMenu();
    }

    private void UpdateMenuNotification()
    {
        if (_menu.Stage is MenuStage.Closed or MenuStage.Transition)
        {
            _menuShownSince = float.PositiveInfinity;
            return;
        }

        _menuShownSince = Math.Min(_menuShownSince, Time.unscaledTime);
        if (Time.unscaledTime - _menuShownSince >= MenuSettleSeconds) Notifications.ShowMenuNotification();
    }

    private void ContinueLoading()
    {
        if (_start is not { Step: RideStep.Loading } start || Level.State != LevelState.Menu) return;

        if (!MenuNavigator.IsTakingInput || _menu.Stage is MenuStage.Closed or MenuStage.Transition) return;

        MenuStage stage = start.Start.Stage;

        if (_menu.Stage != stage && !(stage == MenuStage.Bike && MenuNavigator.IsBikePage(_menu.Stage)))
        {
            Log.Warning($"Level didn't start, back on {_menu.Stage}");
            _start = null;
            return;
        }

        if (stage is not (MenuStage.Bike or MenuStage.DailyRides)) return;

        if (!start.HasRepeated)
        {
            Log.Info("Level didn't start, pressing start again");
            _start = start with { HasRepeated = true };
        }

        StartHere(start.Start);
    }

    private void StartHere(StartMessage start)
    {
        switch (start.Stage)
        {
            case MenuStage.Bike:
                MenuNavigator.StartLevel();
                break;
            case MenuStage.DailyRides:
                MenuNavigator.PressAccept();
                break;
            case MenuStage.CustomRides when !CustomRidesBridge.StartForLobby(start.Code, out string? problem):
                Log.Warning($"Can't start custom ride ({problem})");
                _start = null;
                break;
        }
    }

    private static string Describe(StartMessage start, string verb) => start.Stage switch
    {
        MenuStage.DailyRides => $"{verb} Daily Ride",
        MenuStage.CustomRides => $"{verb} custom ride {start.Code}",
        _ => $"{verb} level",
    };

    private void ResetReadiness()
    {
        _round++;
        _ready = ReadyState.NotReady;

        _readiness.Clear();
        _follower.Reset();
    }

    private void SetReady(ReadyState ready)
    {
        _ready = ready;

        _follower.Reset();
        if (_session is not { } session) return;

        if (session.IsHost) _readiness[_localId] = LocalReady();
        else SendReady(session);
    }

    private ReadyMessage LocalReady() => new(_round, _ready, _menu.Stage, LocalIssue, ReadLockedContent(), IsSpectator);

    private void RememberRoster(RosterEntry[] roster)
    {
        _rosterIds.Clear();
        _ridersInMenu.Clear();

        foreach (RosterEntry entry in roster)
        {
            _rosterIds.Add(entry.Id);
            if (!entry.IsRiding) _ridersInMenu.Add(entry.Id);
        }
    }

    private static RidePick? PickOf(MenuState menu)
    {
        if (!MenuNavigator.IsMountainPick(menu.Stage) && !MenuNavigator.IsBikePage(menu.Stage)) return null;

        bool isNight = menu.TimeOfDay == NightTime;
        return new RidePick(menu.Stage, menu.MountainId, menu.MountainTimeKey, isNight, menu.TrailKey, menu.ModeKey);
    }

    private string[] ReadLockedContent()
    {
        if (!Level.IsInLevel) _lockedContent = Unlocks.Locked;
        return _lockedContent;
    }

    private enum RideStep
    {
        Queued,
        Following,
        Loading,
    }

    public enum LevelStep
    {
        Wait,
        InRide,
        Leave,
    }

    private sealed record RideStart(StartMessage Start, RideStep Step, bool IsLate, bool HasRepeated = false);
}
