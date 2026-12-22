using LmdTogether.Audio;
using LmdTogether.Config;
using LmdTogether.Game;
using LmdTogether.Ghosts;
using LmdTogether.Multiplayer;
using LmdTogether.Network;
using LmdTogether.Skills;
using LmdTogether.Steam;
using LmdTogether.Views;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Core;

internal sealed partial class TogetherController
{
    private const float ReconnectDelaySeconds = 2f;
    private const int MaxReconnectAttempts = 5;
    private const int CaptureFallbackFrames = 5;

    private readonly TogetherSettings _settings;

    private readonly SteamLobby _lobby;
    private readonly LobbyCoordinator _coordinator;
    private readonly GhostRiders _ghosts;
    private readonly LobbyBikes _lobbyBikes = new();
    private readonly List<NameTag> _nameTags = new();
    private readonly RaceTracker _race = new();
    private readonly Kicking _kicking;
    private readonly Interval _sendInterval = new(1f / RiderConnection.SendRateHz);
    private readonly Chat _chat = new();
    private readonly Spectator _spectator;
    private readonly TogetherWindow _window;
    private readonly List<(Func<KeyCode> Key, Action Action)> _hotkeys;
    private readonly GhostAudio _ghostAudio;
    private readonly Bananas _bananas;

    private RiderConnection? _session;
    private LocalRider? _rider;
    private int _lastGuiFrame;
    private float _reconnectAt = -1f;
    private int _reconnectAttempts;
    private bool? _wasRunningInBackground;

    public TogetherController(TogetherSettings settings, HarmonyLib.Harmony harmony)
    {
        _settings = settings;
        _lobby = new SteamLobby(settings, harmony);
        _coordinator = new LobbyCoordinator(settings, _lobby.HandOver);
        _ghosts = new GhostRiders(settings);
        _spectator = new Spectator(settings, _lobby, _race, _ghosts);
        _window = new TogetherWindow(settings, _lobby, _coordinator, _chat, _spectator, LeaveLobby, RemoveRider);
        _kicking = new Kicking(SendSkillMessage);
        _bananas = new Bananas(SendSkillMessage);

        LobbyLock.Install(harmony, IsInputBlocked);
        Level.Install(harmony, _coordinator.OnLevelLoading);
        MenuNavigator.Install(harmony);
        PauseMenuEntry.Install(_window.Open);
        CustomRidesBridge.Install(harmony, _coordinator.CanStartCustomRide, _coordinator.CanStartPlaylist);
        KeepRiding.Install(harmony, () => settings.KeepRidingWhilePaused && _session is { HasPeers: true });
        TextTyping.Install(harmony);

        _lobby.Entered += StartSession;
        _lobby.OwnerChanged += StartSession;
        _lobby.Left += EndSession;
        _lobby.MemberJoined += OnMemberJoined;
        _lobby.MemberLeft += OnMemberLeft;
        _lobby.Removed += LeaveLobby;
        _lobby.ChatReceived += _chat.Receive;

        _hotkeys = new List<(Func<KeyCode>, Action)>
        {
            (() => settings.ReadyKey, _coordinator.ToggleReady),
            (() => settings.ReadyControllerKey, ToggleReadyInMenu),
            (() => settings.KickLeftKey, () => Kick(isToTheRight: false)),
            (() => settings.KickRightKey, () => Kick(isToTheRight: true)),
            (() => settings.KickLeftControllerKey, () => Kick(isToTheRight: false)),
            (() => settings.KickRightControllerKey, () => Kick(isToTheRight: true)),
            (() => settings.LobbyWindowKey, _window.Toggle),
            (() => settings.ChatKey, _chat.Open),
            (() => settings.ChatControllerKey, () => _chat.OpenOnController(_lobby)),
            (() => settings.LobbyWindowControllerKey, _window.Toggle),
        };

        _ghostAudio = new GhostAudio(settings, harmony);

        CameraFeed.Install(harmony);
        BikeParking.Install(harmony);
        BikeSpin.Install(harmony);

        if (_lobby.IsSteamStarted) _lobby.JoinFromCommandLine();
    }

    private LobbyRules Rules => _lobby.CurrentRules;
    private LocalRider? RiderInLevel => Level.IsInLevel ? _rider : null;
    private bool IsSpectating => _session is not null && _coordinator.IsSpectator && Level.IsInLevel;
    private bool IsUiOpen => GameUi.Window.IsOpen || _chat.IsTyping;
    private bool IsBananaOn => Rules.Bananas && _session is not null && RiderInLevel is not null;

    private bool IsRaceShown =>
        _session is not null && Level.IsInLevel && !Level.IsExiting && !Level.IsHighscoreOpen && !Level.IsHudHidden &&
        (Level.IsHudOrScreenShown || _race.Progress.HasFinished);

    public void Update()
    {
        _settings.ReloadIfChanged();
        if (!_settings.IsEnabled && (_lobby.IsInLobby || _session is not null)) LeaveLobby();

        if (_settings.IsEnabled && Input.anyKeyDown) HandleHotkeys();

        InputPause.Update();
        _window.Update(_session);
        _chat.Update(_lobby, isInLobby: _session is not null);
        _spectator.Update(RiderInLevel, IsSpectating, IsRaceShown, IsUiOpen);

        _lobby.Update();
        _session?.Update(_coordinator.RosterIds);

        if (_session is { IsOpen: true } session)
        {
            _ghosts.SendLook(session, !Level.IsInLevel);
        }

        UpdateReconnect();

        UpdateRider();
        KeepRiding.Update();
        LobbyLock.Update(isInLobby: _session is not null);

        LocalRider? rider = RiderInLevel;
        bool isRiding = !_spectator.IsWatching && !IsSpectating;

        if (rider is not null)
        {
            UpdateRace(rider);
            _kicking.Update(rider, isOn: _session is not null && Rules.KickOffBike && isRiding);
        }

        if (rider is not null && IsBananaOn)
        {
            _bananas.Update(rider, _lobby.LocalId, isRiding, _ghosts.Riders);
            bool canDrop = isRiding && !_race.Progress.HasFinished && !IsUiOpen && !GameUi.Window.IsEditing;
            if (canDrop) HandleBananaKey(rider);
            else _bananas.Cancel();
        }
        else
        {
            _bananas.Clear(BananaOffReason());
        }

        _coordinator.Update();
        _lobbyBikes.Update(_ghosts.Looks, isShown: _session is not null && !Level.IsInLevel);

        if (_session is { IsOpen: true } menuSession && !Level.IsInLevel)
        {
            _lobbyBikes.SendPose(menuSession);
        }

        ShowUi();
        if (_session is null || !Level.IsInLevel || !Rules.KickOffBike) _kicking.HideCooldown();

        _ghosts.Render(_rider?.Camera, _rider?.HasLightsOn);
        _ghostAudio.Update(_ghosts.Riders, _rider, _spectator.IsWatching);
    }

    public void LateUpdate()
    {
        if (RiderInLevel is { } rider) _kicking.Animate(rider);

        _spectator.FeedCamera();
        ShowNameTags();
        if (Time.frameCount - _lastGuiFrame > CaptureFallbackFrames) SendSnapshot();
    }

    public void OnGui()
    {
        if (Event.current.type != EventType.Repaint) return;

        _lastGuiFrame = Time.frameCount;
        SendSnapshot();
    }

    public void Shutdown()
    {
        LeaveLobby();
        _ghostAudio.Stop();
    }

    private string BananaOffReason()
    {
        if (!Rules.Bananas) return "bananas turned off";

        return _session is null ? "left the lobby" : "not in a level";
    }

    private void HandleHotkeys()
    {
        if (_chat.IsTyping || GameUi.Window.IsEditing) return;

        foreach ((Func<KeyCode> key, Action action) in _hotkeys)
        {
            KeyCode pressed = key();
            if (GameUi.Window.IsOpen && !IsWindowKey(pressed) && !IsChatKey(pressed)) continue;

            if (Input.GetKeyDown(pressed)) action();
        }
    }

    private void ShowUi()
    {
        bool isPrepared = GameUi.TryPrepare();
        bool areNotificationsHidden = !_settings.ShowNotifications || Level.IsHudHidden;
        Notifications.Update(canShow: Level.IsInLevel || Level.IsMenuOpen, isHidden: areNotificationsHidden);
        if (!isPrepared) return;

        LobbyCard? card = _coordinator.Card;
        bool hasLobby = _session is not null && !Level.IsInLevel && _coordinator.IsPanelShown && card is not null;
        bool isCompact = hasLobby && _coordinator.IsPanelCompact;
        bool isRaceShown = IsRaceShown;

        GameUi.ShowLobby(card, hasLobby && !isCompact, hasLobby && isCompact);
        GameUi.ShowStandings(_race.Rows, isRaceShown && _race.Rows.Count > 0);
        GameUi.ShowKickTimer(_kicking.CooldownText, isRaceShown);
        bool isBananaTimerShown = isRaceShown && IsBananaOn && !_spectator.IsWatching && !_race.Progress.HasFinished;
        GameUi.ShowBananaTimer(_bananas.CooldownText, isBananaTimerShown);

        bool isLobbyButtonShown = isRaceShown && Level.IsResultOpen && !_spectator.IsWatching;
        string lobbyText = isLobbyButtonShown ? _window.ResultButtonText : string.Empty;
        StandingsButton clicked = GameUi.ShowStandingsButtons(_spectator.ButtonText, lobbyText);
        if (IsUiOpen) return;

        if (clicked == StandingsButton.Spectate) _spectator.WatchFirst();
        else if (clicked == StandingsButton.Lobby) _window.Open();
    }

    private bool IsInputBlocked(GameInput input)
    {
        if (IsUiOpen) return true;

        if (input is GameInput.Restart or GameInput.RestartCheckpoint) return IsSpectating;

        return _coordinator.IsInputBlocked(input);
    }

    private bool IsWindowKey(KeyCode key) =>
        key == _settings.LobbyWindowKey || key == _settings.LobbyWindowControllerKey;

    private bool IsChatKey(KeyCode key) => key == _settings.ChatKey || key == _settings.ChatControllerKey;

    private void ToggleReadyInMenu()
    {
        if (!Level.IsInLevel) _coordinator.ToggleReady();
    }

    private void LeaveLobby()
    {
        _lobby.Leave();
        EndSession();
    }

    private void EndSession()
    {
        StopSession();
        KeepRunningInBackground(false);
        _reconnectAttempts = 0;
        _ghosts.Forget();
        _race.Reset();
        _coordinator.Forget();
        _chat.Forget();
        _window.Forget();
    }

    private void OnMemberJoined(SteamId riderId)
    {
        _chat.NoteJoined(riderId);
        _coordinator.AddMember(riderId);
    }

    private void RemoveRider(SteamId riderId)
    {
        _chat.NoteRemoved(riderId);
        _lobby.Remove(riderId);
        _session?.Drop(riderId);
    }

    private void StartSession()
    {
        CloseSession();

        SteamId localId = _lobby.LocalId;
        SteamId hostId = _lobby.OwnerId;
        RiderConnection? session = hostId == localId
            ? RiderConnection.Host(localId, _lobby.Contains, _coordinator.IsRiderInMenu)
            : RiderConnection.Connect(localId, hostId, _coordinator.IsInRoster, _coordinator.IsRiderInMenu);

        if (session is null)
        {
            Log.Error("Steam relay unavailable");
            LeaveLobby();
            return;
        }

        _session = session;
        _reconnectAt = -1f;

        Subscribe(session);
        _coordinator.Attach(session, localId, _lobby.Members);
        KeepRunningInBackground(true);
    }

    private void StopSession()
    {
        CloseSession();
        _coordinator.Detach();
    }

    private void CloseSession()
    {
        if (_session is not { } session) return;

        _session = null;

        Unsubscribe(session);
        session.Stop();
    }

    private void Subscribe(RiderConnection session)
    {
        session.SnapshotReceived += OnSnapshotReceived;
        session.PacketReceived += OnPacketReceived;
        session.PeerLeft += _coordinator.RemoveReadiness;
        session.Disconnected += OnDisconnected;
    }

    private void Unsubscribe(RiderConnection session)
    {
        session.SnapshotReceived -= OnSnapshotReceived;
        session.PacketReceived -= OnPacketReceived;
        session.PeerLeft -= _coordinator.RemoveReadiness;
        session.Disconnected -= OnDisconnected;
    }

    private void KeepRunningInBackground(bool isKept)
    {
        if (isKept)
        {
            _wasRunningInBackground ??= Application.runInBackground;
            Application.runInBackground = true;
        }
        else if (_wasRunningInBackground is { } before)
        {
            Application.runInBackground = before;
            _wasRunningInBackground = null;
        }
    }

    private void OnDisconnected()
    {
        _reconnectAt = Time.unscaledTime + ReconnectDelaySeconds;
        Log.Warning("Connection lost, reconnecting...");
    }

    private void UpdateReconnect()
    {
        if (_session is { IsOpen: true }) _reconnectAttempts = 0;

        if (_reconnectAt < 0f || Time.unscaledTime < _reconnectAt) return;

        _reconnectAt = -1f;
        if (!_lobby.IsInLobby) return;

        if (++_reconnectAttempts > MaxReconnectAttempts)
        {
            Log.Error("Reconnect failed");
            LeaveLobby();
            return;
        }

        StartSession();
    }

    private void OnMemberLeft(SteamId riderId)
    {
        _chat.NoteLeft(riderId);
        _session?.Drop(riderId);
        _coordinator.RemoveMember(riderId);
        _ghosts.Remove(riderId);
        _race.Remove(riderId);
    }

    private void UpdateRider()
    {
        _rider = LocalRider.Refresh(_rider);

        switch (Level.Update(_rider))
        {
            case LevelChange.Entered:
                _coordinator.OnLevelEntered();
                break;

            case LevelChange.Left:
                _ghosts.Clear();
                KeepRiding.Reset();
                break;

            case LevelChange.Exited:
                OnLevelExited();
                break;
        }
    }

    private void OnLevelExited()
    {
        Unlocks.Invalidate();

        IReadOnlyList<RaceStanding> standings =
            _race.GetStandings(_lobby.LocalId, isLocalCrashed: false, isLocalShown: true);
        bool leavesLobby = _coordinator.OnLevelExited(standings);

        _race.Reset();
        if (leavesLobby) LeaveLobby();
    }

    private void ShowNameTags()
    {
        _nameTags.Clear();

        bool isShown = _settings.ShowNameTags && Level.IsInLevel && !Level.IsExiting && !Level.IsPauseOpen &&
                       RiderInLevel is not null;

        if (isShown)
        {
            foreach ((SteamId riderId, GhostRider ghost) in _ghosts.Riders)
            {
                _nameTags.Add(new NameTag(riderId, ghost.TagAnchor));
            }
        }

        GameUi.ShowNameTags(_nameTags, RiderInLevel?.Camera);
    }

    private void UpdateRace(LocalRider rider)
    {
        if (_session is not { } session) return;

        _race.Update(rider, _lobby.LocalId, _lobby.OwnerId, _settings.ShowStandings, isLocalShown: !IsSpectating);
        if (_race.TryTakeFinishReport(out RaceFinish finish)) session.SendFromRider(finish);
    }

    private void SendSnapshot()
    {
        if (IsSpectating || RiderInLevel is not { } rider || Level.Track is null) return;

        if (!_sendInterval.HasElapsedAtFixedRate()) return;

        if (_session is not { HasPeers: true } session) return;

        PacketWriter packet = session.BeginSnapshot();
        WriteSnapshot(ref packet, rider);
        session.SendSnapshot(packet);
    }

    private void WriteSnapshot(ref PacketWriter packet, LocalRider rider)
    {
        rider.WriteSnapshot(ref packet, _race.Progress);
        _ghostAudio.WriteSounds(ref packet, rider);

        DronePose.Write(ref packet, DroneBridge.ReadPose());
    }

    private void OnSnapshotReceived(SteamId riderId, PacketReader packet)
    {
        if (RiderInLevel is not { } rider) return;

        SnapshotHeader header = RiderSnapshot.PeekHeader(packet.Rest);

        if (header.TrackHash != Level.Track?.Hash)
        {
            _ghosts.DestroyGhost(riderId);
            return;
        }

        if (_ghosts.Read(riderId, header, ref packet) is not { } snapshot) return;

        _race.Receive(riderId, snapshot);
        _ghosts.Receive(riderId, snapshot, rider);
    }

    private void OnPacketReceived(SteamId sender, PacketType type, PacketReader packet)
    {
        switch (type)
        {
            case PacketType.Look:
                _ghosts.ReceiveLook(sender, packet);
                break;

            case PacketType.RaceFinished:
                _race.Receive(sender, RaceFinish.Read(ref packet));
                break;

            case PacketType.MenuPose:
                if (!Level.IsInLevel) _lobbyBikes.ReceivePose(sender, packet);
                break;

            case PacketType.Kick:
                ReceiveKick(sender, KickMessage.Read(ref packet));
                break;

            case PacketType.Banana:
                if (IsBananaOn) _bananas.Receive(sender, BananaMessage.Read(ref packet), Rules.BananaLimit);
                break;

            case PacketType.BananaTaken:
                if (IsBananaOn) _bananas.Receive(BananaTakenMessage.Read(ref packet));
                break;

            case PacketType.Invited when _session is { IsHost: true }:
                _lobby.AllowInvited(InvitedMessage.Read(ref packet).FriendId);
                break;

            default:
                _coordinator.Receive(sender, type, packet);
                break;
        }
    }

    private void Kick(bool isToTheRight)
    {
        if (_spectator.IsWatching || IsSpectating)
        {
            _spectator.Switch(isToTheRight ? 1 : -1);
            return;
        }

        if (_session is null || !Rules.KickOffBike || RiderInLevel is not { } rider) return;

        if (DroneBridge.IsFlying) return;

        _kicking.Kick(rider, _ghosts.Riders, isToTheRight, Rules);
    }

    private void HandleBananaKey(LocalRider rider)
    {
        KeyCode key = _settings.BananaKey;
        KeyCode controllerKey = _settings.BananaControllerKey;

        if (DroneBridge.IsFlying)
        {
            _bananas.Cancel();
            return;
        }

        if (Input.GetKeyDown(key) || Input.GetKeyDown(controllerKey)) _bananas.Press(rider);

        if (Input.GetKeyUp(key) || Input.GetKeyUp(controllerKey)) _bananas.Release(rider, _lobby.LocalId, Rules);
    }

    private void SendSkillMessage(IPacketMessage message) => _session?.SendFromRider(message);

    private void ReceiveKick(SteamId kickerId, KickMessage kick)
    {
        if (!Rules.KickOffBike || RiderInLevel is not { } rider) return;

        _kicking.Receive(rider, _ghosts.Riders, kickerId, kick, _lobby.LocalId);
    }
}
