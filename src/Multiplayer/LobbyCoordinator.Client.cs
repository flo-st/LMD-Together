using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Network;
using LmdTogether.Views;
using UnityEngine;

namespace LmdTogether.Multiplayer;

internal sealed partial class LobbyCoordinator
{
    private MenuStage _reportedStage;
    private RiderIssue _reportedIssue;
    private float _nextReportAt;
    private string[]? _sentLocked;
    private bool _isLeavingWithLobby;
    private string _shownRideCode = string.Empty;
    private string _lockedRide = string.Empty;

    private string LobbyNotification => _phase == LobbyPhase.Riding
        ? $"The lobby is riding, {ReadyKey} to ready up"
        : $"Joined the lobby, {ReadyKey} to ready up";

    private void ResetClient(bool keepsRide)
    {
        _reportedStage = MenuStage.Closed;
        _reportedIssue = RiderIssue.None;
        _nextReportAt = 0f;
        _sentLocked = null;
        if (!keepsRide) _isLeavingWithLobby = false;

        _shownRideCode = string.Empty;
        _lockedRide = string.Empty;
    }

    private void ReceiveAsClient(PacketType type, PacketReader packet)
    {
        switch (type)
        {
            case PacketType.LobbyState:
                OnLobbyState(LobbyState.Read(ref packet));
                break;

            case PacketType.StartLevel:
                OnStart(StartMessage.Read(ref packet));
                break;

            case PacketType.HostLeftLevel when Level.IsInLevel || Level.State == LevelState.Leaving:
                LeaveLevelWithLobby("Host left level, leaving too");
                break;
        }
    }

    private void UpdateClient(RiderConnection session)
    {
        if (!session.IsOpen) return;

        if (IsReportDue()) SendReady(session);

        ShowHostRide();
        CheckLevel();

        bool isMenuShown = _menu.Stage is not (MenuStage.Closed or MenuStage.Transition);

        if (_start is { Step: RideStep.Queued } queued && isMenuShown)
        {
            _start = null;

            if (_phase == LobbyPhase.Riding)
            {
                Log.Info(Describe(queued.Start, "Joining next"));
                BeginStart(queued.Start, isLate: true);
            }
        }

        if (_start is { Step: RideStep.Following } following)
        {
            ContinueStart(following);
            return;
        }

        if (_ready != ReadyState.NotReady && IsHostDailyDifferent)
        {
            SetReady(ReadyState.NotReady);
            Log.Warning("Daily Ride differs from the host's");
            return;
        }

        if (!HasLobbyState || _hostMenu.Stage is MenuStage.Closed or MenuStage.Transition) return;

        string locked = PickOf(_hostMenu)?.FindLocked(ReadLockedContent()) ?? string.Empty;
        if (locked != _lockedRide && locked.Length > 0) Log.Info($"Host picked {locked}, locked for you, waiting");

        _lockedRide = locked;

        if (_phase == LobbyPhase.Riding)
        {
            bool canFollow = locked.Length == 0 && !MenuNavigator.IsAtRide(_menu.Stage, _hostMenu.Stage);
            if (canFollow) _follower.Follow(_menu, _hostMenu);

            return;
        }

        if (_menu.Stage == MenuStage.Transition) return;

        bool isHostOnBike = MenuNavigator.IsBikePage(_hostMenu.Stage);
        ReadyState moved = ReadyAfterMoving(_ready, IsAtHostSpot(_menu, _hostMenu), isHostOnBike);
        if (moved != _ready) SetReady(moved);

        if (_ready == ReadyState.Following && locked.Length == 0) _follower.Follow(_menu, _hostMenu);
    }

    private void CheckLevel()
    {
        if (!HasLobbyState || !Level.IsInLevel || _isLeavingWithLobby) return;

        if (_start is { Step: RideStep.Following or RideStep.Loading }) return;

        switch (LevelStepFor(_phase, _ride, Level.Ride, _isInLobbyRide))
        {
            case LevelStep.InRide:
                _isInLobbyRide = true;
                Log.Info("Already on the lobby's trail, joined the ride");
                break;

            case LevelStep.Leave:
                LeaveLevelWithLobby(_phase == LobbyPhase.Riding ? "Lobby rides elsewhere" : "Lobby isn't riding");
                Notifications.ShowInMenu(LobbyNotification);
                break;
        }
    }

    private bool IsReportDue()
    {
        if (_menu.Stage != _reportedStage || LocalIssue != _reportedIssue) return true;

        if (Time.unscaledTime < _nextReportAt) return false;

        foreach (RosterEntry entry in _roster)
        {
            if (entry.Id != _localId) continue;

            return entry.Ready != _ready || entry.IsRiding != Level.IsInLevel || entry.IsSpectator != IsSpectator;
        }

        return true;
    }

    private void SendReady(RiderConnection session)
    {
        string[] locked = ReadLockedContent();
        bool hasLockedChanged = _sentLocked is null || !_sentLocked.AsSpan().SequenceEqual(locked);
        ReadyMessage ready = LocalReady() with { Locked = hasLockedChanged ? locked : null };

        session.Send(ready);
        if (hasLockedChanged) _sentLocked = locked;

        _reportedStage = ready.Stage;
        _reportedIssue = ready.Issue;
        _nextReportAt = Time.unscaledTime + HeartbeatSeconds;
    }

    private void ShowHostRide()
    {
        bool isOnHostRide = _hostMenu.Stage == MenuStage.CustomRides && _menu.Stage == MenuStage.CustomRides;

        if (!isOnHostRide || _activityCode.Length == 0)
        {
            _shownRideCode = string.Empty;
            return;
        }

        if (_activityCode == _shownRideCode) return;

        _shownRideCode = _activityCode;
        CustomRidesBridge.ShowForLobby(_activityCode);
    }

    private void OnStart(StartMessage start)
    {
        if (!CanRide(start)) return;

        if (!Level.IsMenuOpen)
        {
            if (_isLeavingWithLobby)
            {
                _start = new RideStart(start, RideStep.Queued, IsLate: true);
            }

            return;
        }

        Log.Info(Describe(start, "Host starts"));
        BeginStart(start, isLate: false);
    }

    private void JoinRide()
    {
        if (_start is { Step: RideStep.Following } || !Level.IsMenuOpen || _lockedRide.Length > 0) return;

        MenuStage stage = _hostMenu.Stage == MenuStage.Customization ? MenuStage.Bike : _hostMenu.Stage;
        var start = new StartMessage(stage, _activityCode);
        if (!CanRide(start)) return;

        if (IsHostDailyDifferent)
        {
            Log.Warning("Daily Ride differs from the host's");
            return;
        }

        Log.Info(Describe(start, "Joining"));
        BeginStart(start, isLate: true);
    }

    private static bool CanRide(StartMessage start)
    {
        if (start.Stage != MenuStage.CustomRides || CustomRidesBridge.IsInstalled) return true;

        Log.Warning("Custom ride unavailable");
        return false;
    }

    private void BeginStart(StartMessage start, bool isLate)
    {
        _lockedRide = PickOf(_hostMenu with { Stage = start.Stage })?.FindLocked(ReadLockedContent()) ?? string.Empty;

        if (_lockedRide.Length > 0)
        {
            Log.Warning($"{_lockedRide} locked");
            _start = null;
            return;
        }

        _start = new RideStart(start, RideStep.Following, isLate);
        if (!isLate) _follower.Reset();
    }

    private void ContinueStart(RideStart start)
    {
        if (_menu.Stage == MenuStage.Closed)
        {
            _start = start with { Step = RideStep.Loading };
            return;
        }

        if (_follower.IsStuck)
        {
            Log.Warning("Can't follow host into level");
            _start = null;
            return;
        }

        int challenge = start.IsLate ? _hostMenu.Challenge : -1;
        if (!_follower.Follow(_menu, _hostMenu with { Stage = start.Start.Stage, Challenge = challenge })) return;

        _start = start with { Step = RideStep.Loading };

        _follower.Reset();
        StartHere(start.Start);
    }

    private void OnLobbyState(LobbyState state)
    {
        if (state.Phase != LobbyPhase.Riding) EndStart(hasLeftRiding: _phase == LobbyPhase.Riding);

        if (state.Round != _round) StartRound(state.Round);

        _phase = state.Phase;
        _hostMenu = state.HostMenu;
        _activityCode = state.ActivityCode;
        _ride = state.Ride;
        bool wasListed = _rosterIds.Contains(_localId);
        _roster = state.Roster;
        RememberRoster(state.Roster);

        foreach (RosterEntry entry in state.Roster)
        {
            _wins[entry.Id] = entry.Wins;
        }

        if (!wasListed && _rosterIds.Contains(_localId)) _sentLocked = null;
    }

    private void EndStart(bool hasLeftRiding)
    {
        bool isLateFollowing = _start is { Step: RideStep.Following, IsLate: true };
        bool isStarting = _start is { Step: RideStep.Following or RideStep.Loading };
        if (!isLateFollowing && !(hasLeftRiding && isStarting)) return;

        _start = null;
        _follower.Reset();
        Log.Info("The lobby left the level before you got there");
    }

    private void StartRound(int round)
    {
        _round = round;
        _ready = ReadyState.NotReady;
        _follower.Reset();
    }
}
