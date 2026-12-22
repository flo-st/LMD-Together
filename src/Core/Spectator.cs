using LmdTogether.Config;
using LmdTogether.Game;
using LmdTogether.Ghosts;
using LmdTogether.Steam;
using LmdTogether.Views;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Core;

internal sealed class Spectator
{
    private const string InputHolder = "Spectate";
    private const KeyCode SpectateKey = KeyCode.F;
    private const KeyCode WatchPreviousControllerKey = KeyCode.JoystickButton4;
    private const KeyCode WatchNextControllerKey = KeyCode.JoystickButton5;
    private const float TextCheckSeconds = 0.5f;

    private readonly TogetherSettings _settings;
    private readonly SteamLobby _lobby;
    private readonly RaceTracker _race;
    private readonly GhostRiders _ghosts;
    private readonly List<WatchTarget> _watchOrder = new();
    private readonly Interval _textCheck = new(TextCheckSeconds);

    private WatchTarget? _watched;
    private WatchTarget? _textFor;
    private LocalRider? _rider;
    private bool _isSpectating;
    private bool _isUiOpen;
    private bool _wasUiOpen;
    private string _buttonText = string.Empty;
    private string _barTitle = string.Empty;
    private string _switchText = string.Empty;
    private string _backText = string.Empty;

    public Spectator(TogetherSettings settings, SteamLobby lobby, RaceTracker race, GhostRiders ghosts)
    {
        _settings = settings;
        _lobby = lobby;
        _race = race;
        _ghosts = ghosts;
    }

    public bool IsWatching => _watched is not null;
    public string ButtonText { get; private set; } = string.Empty;

    private static bool IsInPause => KeepRiding.IsMenuShown || Level.IsPauseOpen;
    private bool CanSwitch => !IsInPause && !_isUiOpen && !_wasUiOpen;

    private bool CanWatch => Level.IsInLevel && (_race.Progress.HasFinished || _isSpectating) &&
                             _rider is not null && _watchOrder.Count > 0;

    public void Update(LocalRider? rider, bool isSpectating, bool isRaceShown, bool isUiOpen)
    {
        _rider = rider;
        _isSpectating = isSpectating;
        _wasUiOpen = _isUiOpen;
        _isUiOpen = isUiOpen;

        RefreshWatchOrder();
        UpdateParking();
        if (_isSpectating && _watched is null && CanSwitch) TryWatch(1);

        bool canStart = _watched is null && CanWatch && isRaceShown && Level.IsResultOpen;

        if (_watched is { } current && CanWatch) KeepWatched(current);

        if (_watched is not null)
        {
            bool isBack = Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace) ||
                          Input.GetKeyDown(KeyCode.JoystickButton1);
            if (!CanWatch || (isBack && !_isSpectating && CanSwitch)) StopWatching();
            else if (CanSwitch && Input.GetKeyDown(WatchPreviousControllerKey)) TryWatch(-1);
            else if (CanSwitch && Input.GetKeyDown(WatchNextControllerKey)) TryWatch(1);
        }
        else if (canStart && CanSwitch)
        {
            if (Input.GetKeyDown(SpectateKey) || Input.GetKeyDown(WatchPreviousControllerKey)) TryWatch(1);
        }

        if (Level.IsInLevel) RefreshTexts();

        ButtonText = canStart && _watched is null ? _buttonText : string.Empty;

        bool isBarShown = _watched is not null && !IsInPause && !Level.IsHudHidden;
        SpectatorButton clicked = GameUi.ShowSpectatorBar(_barTitle, _switchText, _backText, isBarShown);
        if (clicked == SpectatorButton.Switch && CanSwitch) TryWatch(1);
        else if (clicked == SpectatorButton.Back && !_isSpectating && CanSwitch) StopWatching();

        Level.HideRestartPrompt(_watched is not null);
        Level.HideCheckpointSigns(_watched is not null);
    }

    public void Switch(int step)
    {
        if (_watched is not null && CanSwitch) TryWatch(step);
    }

    public void WatchFirst()
    {
        if (_watched is null && CanSwitch) TryWatch(1);
    }

    public void FeedCamera()
    {
        if (_watched is { } watched && _ghosts.Riders.TryGetValue(watched.RiderId, out GhostRider? ghost) &&
            ghost.IsAlive)
        {
            Transform? watchedDrone = watched.IsDrone ? ghost.Drone : null;

            if (watchedDrone is { } drone)
            {
                var heading = Quaternion.Euler(0f, drone.eulerAngles.y, 0f);
                CameraFeed.Feed(drone, drone.position, heading, ghost.DroneVelocity);
            }
            else
            {
                CameraFeed.Feed(ghost.BikeTransform, ghost.Position, ghost.Rotation, ghost.Velocity);
            }

            Spectating.Watch(ghost.BikeTransform, ghost.ShownRagdoll, watchedDrone);
            return;
        }

        if (CameraFeed.IsActive) CameraFeed.Stop();

        if (Spectating.IsWatching) Spectating.Stop();
    }

    private void RefreshWatchOrder()
    {
        _watchOrder.Clear();
        bool canSpectate = _race.Progress.HasFinished || _isSpectating;
        if (!canSpectate || !Level.IsInLevel || _ghosts.Riders.Count == 0) return;

        SteamId localId = _lobby.LocalId;
        IReadOnlyList<RaceStanding> standings = _race.GetStandings(localId, isLocalCrashed: false, isLocalShown: false);

        for (var index = 0; index < standings.Count; index++)
        {
            RaceStanding standing = standings[index];
            if (standing.RiderId == localId) continue;

            if (!_ghosts.Riders.TryGetValue(standing.RiderId, out GhostRider? ghost) || !ghost.IsAlive) continue;

            _watchOrder.Add(new WatchTarget(standing.RiderId, IsDrone: false));
            if (ghost.Drone != null) _watchOrder.Add(new WatchTarget(standing.RiderId, IsDrone: true));
        }
    }

    private void TryWatch(int step)
    {
        if (!CanWatch) return;

        int count = _watchOrder.Count;
        int index = _watched is { } watched ? _watchOrder.IndexOf(watched) : -1;
        int first = step > 0 ? 0 : count - 1;
        int next = index < 0 ? first : (index + step + count) % count;

        if (_watched is null)
        {
            if (!_isSpectating) InputPause.Hold(InputHolder);
            Level.HideResult(true);
        }

        _watched = _watchOrder[next];

        Ui.PlaySelectSound();
    }

    private void StopWatching()
    {
        if (_watched is null) return;

        _watched = null;

        CameraFeed.Stop();
        Spectating.Stop();
        InputPause.Release(InputHolder);
        Level.HideResult(false);
        Ui.PlaySelectSound();
    }

    private void KeepWatched(WatchTarget current)
    {
        if (_watchOrder.Contains(current)) return;

        var bike = new WatchTarget(current.RiderId, IsDrone: false);
        if (current.IsDrone && _watchOrder.Contains(bike)) _watched = bike;
        else TryWatch(1);
    }

    private void UpdateParking()
    {
        bool isOnTrail = Level.IsInLevel && Level.State is LevelState.Riding or LevelState.Crashed;
        bool isParked = isOnTrail && (_isSpectating || (_watched is not null && !_race.Progress.HasFinished));
        if (isParked && !BikeParking.IsParked && _rider is { } rider) BikeParking.Park(rider);
        else if (!isParked && BikeParking.IsParked) BikeParking.Unpark();
    }

    private void RefreshTexts()
    {
        if (Nullable.Equals(_textFor, _watched) && !_textCheck.HasElapsed()) return;

        _textFor = _watched;
        _buttonText = GameKeys.Join(GameKeys.DescribeClickKey(SpectateKey, WatchPreviousControllerKey), "SPECTATE");

        if (_watched is not { } watched) return;

        string previous = GameKeys.DescribeClickKey(_settings.KickLeftKey, WatchPreviousControllerKey);
        string next = GameKeys.DescribeClickKey(_settings.KickRightKey, WatchNextControllerKey);
        string back = GameKeys.DescribeClickKey(KeyCode.Escape, KeyCode.JoystickButton1);
        _barTitle = $"SPECTATING {SteamUsers.ReadName(watched.RiderId).ToUpperInvariant()}";
        _switchText = GameKeys.Join(GameKeys.Join(previous, next), "SWITCH");
        _backText = _isSpectating ? string.Empty : GameKeys.Join(back, "BACK");
    }

    private readonly record struct WatchTarget(SteamId RiderId, bool IsDrone);
}
