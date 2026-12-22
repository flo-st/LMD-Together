using LmdTogether.Game;
using LmdTogether.Network;
using LmdTogether.Steam;
using LmdTogether.Views;
using Steamworks;

namespace LmdTogether.Multiplayer;

internal sealed partial class LobbyCoordinator
{
    private readonly List<RosterEntry> _shownRiders = new();
    private readonly Comparison<RosterEntry> _byHostThenName;

    private SteamId _shownHostId;

    public LobbyCard? Card { get; private set; }
    public LobbyRow[] Rows => Card?.Rows ?? Array.Empty<LobbyRow>();
    public string PageTitle => Card?.Title ?? string.Empty;

    private void RefreshPanel(RiderConnection session)
    {
        _shownHostId = session.HostId;

        _shownRiders.Clear();

        if (_roster.Length > 0)
        {
            _shownRiders.AddRange(_roster);
        }
        else
        {
            foreach (SteamId id in _members)
            {
                bool isLocal = id == _localId;
                _shownRiders.Add(new RosterEntry(id, ReadyState.NotReady, isLocal, RiderIssue.None, IsRiding: false, 0,
                    IsSpectator: false));
            }
        }

        _shownRiders.Sort(_byHostThenName);

        (SteamId[] lockedRiders, string lockedPart) = FindLockedRiders(session);
        var rows = new LobbyRow[_shownRiders.Count];
        var readyCount = 0;

        for (var index = 0; index < rows.Length; index++)
        {
            RosterEntry entry = _shownRiders[index];
            RiderStatus status = StatusOf(session, entry, lockedRiders);
            bool isHost = entry.Id == session.HostId;
            bool isLocal = entry.Id == _localId;
            rows[index] = new LobbyRow(entry.Id, SteamUsers.ReadName(entry.Id), entry.Wins, isHost, isLocal, status);

            if (status is RiderStatus.Ready or RiderStatus.Following or RiderStatus.Busy or RiderStatus.Spectating)
            {
                readyCount++;
            }
        }

        bool isWaiting = _ready is ReadyState.NotReady or ReadyState.Arrived;
        string prompt = string.Empty;
        if (CanReady(session)) prompt = GameKeys.Join(ReadyClickKey, isWaiting ? "Ready up" : "Unready");

        string count = $"{readyCount}/{rows.Length} ready";
        string details = lockedRiders.Length > 0 ? $"{count}, {lockedPart} locked" : count;

        Card = new LobbyCard(
            rows,
            SteamLobby.MaxMembers,
            DescribePage(session),
            details,
            prompt,
            GameKeys.DescribeClickKey(_settings.LobbyWindowKey, _settings.LobbyWindowControllerKey));
    }

    private (SteamId[] Riders, string Part) FindLockedRiders(RiderConnection session)
    {
        if (session.IsHost)
        {
            List<(SteamId Rider, string Part)> locked = RidersLocked(PickOf(_menu));
            return locked.Count == 0
                ? (Array.Empty<SteamId>(), string.Empty)
                : (locked.Select(entry => entry.Rider).ToArray(), locked[0].Part);
        }

        string? part = PickOf(_hostMenu)?.FindLocked(ReadLockedContent());
        if (part is null && _lockedRide.Length > 0) part = _lockedRide;

        return part is null ? (Array.Empty<SteamId>(), string.Empty) : (new[] { _localId }, part);
    }

    private RiderStatus StatusOf(RiderConnection session, RosterEntry entry, SteamId[] lockedRiders)
    {
        bool isLocal = entry.Id == _localId;
        if (!entry.IsConnected && !isLocal) return RiderStatus.Connecting;

        if (entry.IsSpectator) return RiderStatus.Spectating;

        bool isRiding = isLocal ? Level.IsInLevel : entry.IsRiding;
        if (isRiding) return RiderStatus.Riding;

        if (Array.IndexOf(lockedRiders, entry.Id) >= 0) return RiderStatus.Locked;

        if (entry.Issue != RiderIssue.None) return RiderStatus.Problem;

        ReadyState ready = isLocal ? _ready : entry.Ready;
        if (ready == ReadyState.Following) return RiderStatus.Following;

        if (ready == ReadyState.Ready) return RiderStatus.Ready;

        bool isGatheringHost = entry.Id == session.HostId && _phase == LobbyPhase.Gathering;
        if (!isGatheringHost) return RiderStatus.NotReady;

        if (IsHostOnRideTab) return RiderStatus.Ready;

        return MenuNavigator.IsMountainPick(_hostMenu.Stage) ? RiderStatus.Busy : RiderStatus.NotReady;
    }

    private string DescribePage(RiderConnection session)
    {
        if (_phase == LobbyPhase.Riding) return "Riding";

        return MenuNavigator.PageName(session.IsHost || HasLobbyState ? _hostMenu.Stage : MenuStage.Transition);
    }

    private int CompareHostThenName(RosterEntry left, RosterEntry right)
    {
        int byHost = (right.Id == _shownHostId).CompareTo(left.Id == _shownHostId);
        return byHost != 0
            ? byHost
            : string.Compare(SteamUsers.ReadName(left.Id), SteamUsers.ReadName(right.Id),
                StringComparison.CurrentCulture);
    }
}
