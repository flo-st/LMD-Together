using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Network;
using LmdTogether.Steam;
using LmdTogether.Views;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Multiplayer;

internal sealed partial class LobbyCoordinator
{
    private readonly Dictionary<SteamId, ReadyMessage> _readiness = new();
    private readonly Dictionary<SteamId, string[]> _lockedByRider = new();
    private readonly List<(SteamId Rider, string Part)> _lockedRiders = new();
    private readonly Interval _handOverRetry = new(HandOverRetrySeconds);

    private byte[] _lastState = Array.Empty<byte>();
    private float _nextHeartbeatAt;
    private int _modeChallenge = -1;
    private string _hostAcceptBlock = string.Empty;

    public bool CanResetWins => _session is { IsHost: true } && !Level.IsInLevel && _wins.Count > 0;

    public void ResetWins()
    {
        if (!CanResetWins) return;

        _wins.Clear();
        _lastState = Array.Empty<byte>();
        Notifications.Show("Results reset");
    }

    private void ResetHost()
    {
        _readiness.Clear();
        _lockedByRider.Clear();

        _lastState = Array.Empty<byte>();
        _nextHeartbeatAt = 0f;
    }

    private void ReceiveAsHost(SteamId sender, PacketType type, PacketReader packet)
    {
        if (type == PacketType.Ready && _members.Contains(sender)) OnReady(sender, ReadyMessage.Read(ref packet));
    }

    private bool IsHostInputBlocked(GameInput input, MenuStage stage)
    {
        if (input != GameInput.Accept) return false;

        string reason = HostAcceptBlock(stage);
        if (reason != _hostAcceptBlock)
        {
            _hostAcceptBlock = reason;
            if (reason.Length > 0) Log.Info($"Accept blocked on {stage}, {reason}");
        }

        return reason.Length > 0;
    }

    private string HostAcceptBlock(MenuStage stage)
    {
        if (stage == MenuStage.Bike) return "ready starts the level";

        if (stage == MenuStage.DailyRides) return CanHostStart(stage) ? string.Empty : "Daily Ride can't start";

        List<(SteamId Rider, string Part)> locked = RidersLocked(PickOf(MenuNavigator.Read()));
        return locked.Count == 0 ? string.Empty : $"{locked[0].Part} locked for {SteamUsers.ReadName(locked[0].Rider)}";
    }

    private void EndHostRide(RiderConnection session, bool wasLobbyRide, IReadOnlyList<RaceStanding> standings)
    {
        if (wasLobbyRide) CountWin(standings);

        session.Send(session.BeginPacket(PacketType.HostLeftLevel));
        Log.Info("Left level, lobby back in menu");

        _phase = LobbyPhase.Gathering;

        ResetReadiness();
    }

    private void UpdateHost(RiderConnection session)
    {
        if (_menu.Stage == MenuStage.Mode) _modeChallenge = _menu.Challenge;

        if (_menu.Stage != MenuStage.Transition && _phase != LobbyPhase.Riding) _hostMenu = _menu;

        if (IsReady && _menu.Stage is not (MenuStage.Bike or MenuStage.Transition)) SetReady(ReadyState.NotReady);

        if (_phase == LobbyPhase.Riding)
        {
            bool isLoading = Level.State != LevelState.Menu;
            bool isInMenu = MenuNavigator.IsActivityScreen(_menu.Stage) || MenuNavigator.IsBikePage(_menu.Stage);
            bool isBackInMenu = isInMenu && !IsStarting && !isLoading;

            if (isBackInMenu && FindRiderInLevel() is { } rider)
            {
                HandOverRide(rider);
            }
            else if (isBackInMenu)
            {
                Log.Info($"Lobby back in menu, host on {_menu.Stage}, nobody riding");
                _phase = LobbyPhase.Gathering;
                ResetReadiness();
            }

            BroadcastState(session);
            return;
        }

        _readiness[_localId] = LocalReady();
        _lockedByRider[_localId] = ReadLockedContent();
        _activityCode = MenuNavigator.RideCodeFor(_hostMenu.Stage);

        bool isLocked = RidersLocked(PickOf(_menu)).Count > 0;

        if (_menu.Stage == MenuStage.Bike && !isLocked && CanHostStart(MenuStage.Bike) && IsReady)
        {
            var start = new StartMessage(MenuStage.Bike, string.Empty);
            AnnounceStart(session, start);
            StartHere(start);
        }

        BroadcastState(session);
    }

    private SteamId? FindRiderInLevel()
    {
        foreach (RosterEntry entry in _roster)
        {
            if (entry.Id != _localId && entry.IsRiding && entry.IsConnected) return entry.Id;
        }

        return null;
    }

    private void HandOverRide(SteamId rider)
    {
        if (!_handOverRetry.HasElapsed()) return;

        Log.Info($"Became host in menu during ride, passing host to {SteamUsers.ReadName(rider)}");
        _handOver(rider);
    }

    private bool CanHostStart(MenuStage stage)
    {
        foreach (SteamId id in _members)
        {
            if (id != _localId && !IsSpectating(id) && !IsReadyAt(id, stage)) return false;
        }

        return true;
    }

    private void AnnounceStart(RiderConnection session, StartMessage start)
    {
        Log.Info(Describe(start, "Starting"));
        session.Send(start);

        _start = new RideStart(start, RideStep.Loading, IsLate: false);

        ResetReadiness();

        _phase = LobbyPhase.Riding;
        _activityCode = start.Code;

        if (start.Stage == MenuStage.Bike)
        {
            _hostMenu = _hostMenu with { Stage = MenuStage.Bike, Challenge = _modeChallenge };
        }
    }

    private bool IsSpectating(SteamId id) =>
        id != _localId && _readiness.TryGetValue(id, out ReadyMessage ready) && ready.IsSpectator;

    private bool IsReadyAt(SteamId id, MenuStage stage) =>
        _readiness.TryGetValue(id, out ReadyMessage ready) && ready.Ready == ReadyState.Ready && ready.Stage == stage;

    private List<(SteamId Rider, string Part)> RidersLocked(RidePick? pick)
    {
        _lockedRiders.Clear();
        if (pick is not { } chosen) return _lockedRiders;

        foreach (SteamId id in _members)
        {
            if (_lockedByRider.TryGetValue(id, out string[]? locked) && chosen.FindLocked(locked) is { } part)
            {
                _lockedRiders.Add((id, part));
            }
        }

        return _lockedRiders;
    }

    private void BroadcastState(RiderConnection session)
    {
        if (_roster.Length != _members.Count) _roster = new RosterEntry[_members.Count];

        var listed = 0;

        foreach (SteamId id in _members)
        {
            _roster[listed++] = DescribeRider(session, id);
        }

        RememberRoster(_roster);

        PacketWriter packet = session.BeginPacket(PacketType.LobbyState);

        uint ride = _phase == LobbyPhase.Riding ? Level.Ride : 0;
        new LobbyState(_phase, _round, _hostMenu, _roster, _activityCode, ride).Write(ref packet);
        if (Time.unscaledTime < _nextHeartbeatAt && packet.Written.SequenceEqual(_lastState)) return;

        _lastState = packet.Written.ToArray();
        _nextHeartbeatAt = Time.unscaledTime + HeartbeatSeconds;

        session.Send(packet);
    }

    private RosterEntry DescribeRider(RiderConnection session, SteamId id)
    {
        int wins = _wins.GetValueOrDefault(id);

        if (id == _localId)
        {
            return new RosterEntry(id, _ready, IsConnected: true, RiderIssue.None, Level.IsInLevel, wins, IsSpectator);
        }

        bool isConnected = session.IsConnectedTo(id);

        if (!_readiness.TryGetValue(id, out ReadyMessage ready))
        {
            return new RosterEntry(id, ReadyState.NotReady, isConnected, RiderIssue.None, IsRiding: false, wins,
                IsSpectator: false);
        }

        bool isRiding = ready.Stage == MenuStage.Closed;
        ReadyState shown = isRiding ? ReadyState.NotReady : ready.Ready;
        return new RosterEntry(id, shown, isConnected, ready.Issue, isRiding, wins, ready.IsSpectator);
    }

    private void CountWin(IReadOnlyList<RaceStanding> standings)
    {
        if (standings.Count < 2) return;

        RaceStanding first = standings[0];

        if (!first.Progress.HasFinished)
        {
            Log.Info("Level over, nobody finished");
            return;
        }

        if (RaceTracker.IsUntimedFinish(first.Progress))
        {
            Log.Info("Level over, untimed, no win");
            return;
        }

        var winners = 0;

        foreach (RaceStanding standing in standings)
        {
            if (!RaceTracker.IsTie(first.Progress, standing.Progress)) break;

            _wins[standing.RiderId] = _wins.GetValueOrDefault(standing.RiderId) + 1;
            winners++;
        }

        if (winners > 1) Log.Info($"Level over, {winners} riders tied for the win");
        else Log.Info($"Level over, {SteamUsers.ReadName(first.RiderId)} won against {standings.Count - 1}");
    }

    private void OnReady(SteamId sender, ReadyMessage ready)
    {
        if (ready.Locked is { } locked) _lockedByRider[sender] = locked;
        _readiness[sender] = ready.Round == _round ? ready : ready with { Ready = ReadyState.NotReady };
    }
}
