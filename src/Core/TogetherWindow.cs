using LmdTogether.Config;
using LmdTogether.Game;
using LmdTogether.Multiplayer;
using LmdTogether.Network;
using LmdTogether.Steam;
using LmdTogether.Views;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Core;

internal sealed class TogetherWindow
{
    private const float FriendRefreshSeconds = 3f;
    private const float LobbySearchSeconds = 5f;
    private const float PublishSeconds = 2f;
    private const float ButtonTextCheckSeconds = 0.5f;
    private const int RemoveDepth = 2;

    private static readonly LobbyAccess[] Accesses =
    {
        LobbyAccess.Friends, LobbyAccess.InviteOnly, LobbyAccess.Public,
    };

    private readonly TogetherSettings _settings;
    private readonly SteamLobby _lobby;
    private readonly LobbyCoordinator _coordinator;
    private readonly Chat _chat;
    private readonly Spectator _spectator;
    private readonly Action _leaveLobby;
    private readonly Action<SteamId> _removeRider;
    private readonly Interval _friendRefresh = new(FriendRefreshSeconds);
    private readonly Interval _lobbySearch = new(LobbySearchSeconds);
    private readonly Interval _publishInterval = new(PublishSeconds);
    private readonly Interval _buttonTextCheck = new(ButtonTextCheckSeconds);

    private RiderConnection? _session;
    private List<SteamFriend> _friends = new();
    private List<PublicLobby> _publicLobbies = new();
    private (SteamId Lobby, string Host, bool IsWrong)? _passwordAsk;
    private string _resultButtonText = string.Empty;

    public TogetherWindow(
        TogetherSettings settings,
        SteamLobby lobby,
        LobbyCoordinator coordinator,
        Chat chat,
        Spectator spectator,
        Action leaveLobby,
        Action<SteamId> removeRider)
    {
        _settings = settings;
        _lobby = lobby;
        _coordinator = coordinator;
        _chat = chat;
        _spectator = spectator;
        _leaveLobby = leaveLobby;
        _removeRider = removeRider;
        _lobby.PasswordAsked += (lobbyId, host, isWrong) => _passwordAsk = (lobbyId, host, isWrong);
    }

    private bool IsOwner => _lobby.OwnerId == _lobby.LocalId;

    public string ResultButtonText
    {
        get
        {
            if (_buttonTextCheck.HasElapsed()) _resultButtonText = GameKeys.Join(WindowKey, "LOBBY");

            return _resultButtonText;
        }
    }

    private bool IsAllowed =>
        !Level.IsInLevel || Level.IsPauseOpen || (Level.IsResultOpen && !_spectator.IsWatching);

    private string WindowKey => GameKeys.DescribeClickKey(_settings.LobbyWindowKey, _settings.LobbyWindowControllerKey);

    public void Toggle()
    {
        if (GameUi.Window.IsShown)
        {
            GameUi.Window.Close();
            return;
        }

        if (!IsAllowed || !_lobby.TryStartSteam()) return;

        _friends = _lobby.ListFriends();

        GameUi.Window.Open(MultiplayerPopup);
    }

    public void Update(RiderConnection? session)
    {
        _session = session;

        PauseMenuEntry.Update(WindowKey, _settings.IsEnabled);
        if (!_settings.IsEnabled)
        {
            GameUi.ShowMultiplayerHeader(string.Empty, false);
            if (GameUi.Window.IsShown) GameUi.Window.Close();

            return;
        }

        UpdatePassword();
        if (session is { IsHost: true } && _publishInterval.HasElapsed()) _lobby.Publish(_coordinator.PageTitle);

        bool isHeaderShown = session is null && !Level.IsInLevel && Level.IsMenuOpen && !GameUi.Window.IsShown &&
                             (MenuNavigator.IsMainPage || CustomRidesBridge.IsPlaylistsPageOpen);

        GameUi.ShowMultiplayerHeader(GameKeys.Join(WindowKey, "MULTIPLAYER"), isHeaderShown);
        if (!GameUi.Window.IsShown && !_chat.IsTyping && GameUi.IsWindowEntryClicked()) Open();

        if (!GameUi.Window.IsShown && !_chat.IsTyping && GameUi.IsReadyPromptClicked()) _coordinator.ToggleReady();

        if (!GameUi.Window.IsShown || _chat.IsTyping) return;

        if (!IsAllowed)
        {
            GameUi.Window.Close();
            return;
        }

        if (_friendRefresh.HasElapsed()) _friends = _lobby.ListFriends();

        string backKey = GameKeys.IsMouseMode
            ? $"<color={Ui.OrangeHex}>[RMB]</color>"
            : GameKeys.DescribeKey(KeyCode.Escape, KeyCode.JoystickButton1);
        GameUi.Window.Update(backKey);
    }

    public void Open()
    {
        if (!GameUi.Window.IsShown) Toggle();
    }

    public void Forget()
    {
        _passwordAsk = null;
    }

    private static string DescribeAccess(LobbyAccess access) => access switch
    {
        LobbyAccess.InviteOnly => "Invite only",
        LobbyAccess.Public => "Public",
        _ => "Friends",
    };

    private static LobbyAccess NextAccess(LobbyAccess access, int step)
    {
        int index = Array.IndexOf(Accesses, access);
        return Accesses[(index + step + Accesses.Length) % Accesses.Length];
    }

    private static Action RunAndClose(Action action) => () =>
    {
        GameUi.Window.Close();
        action();
    };

    private static string DescribeFriend(SteamFriend friend, SteamId current)
    {
        if (friend.LobbyId.Value != 0) return friend.LobbyId == current ? "In your lobby" : "In lobby";

        if (friend.IsPlaying) return "Playing";

        return friend.IsOnline ? "Online" : "Offline";
    }

    private static (string Name, Color Tint) GroupOf(SteamFriend friend)
    {
        if (friend.IsPlaying) return ("Playing Lonely Mountains", Ui.Green);

        return friend.IsOnline ? ("Online", Ui.SteamBlue) : ("Offline", Ui.Dim);
    }

    private Popup MultiplayerPopup()
    {
        if (!_lobby.IsInLobby && _session is null)
        {
            return new Popup("Together", string.Empty, WithInvite(new PopupButton[]
            {
                new("Create lobby", RunAndClose(_lobby.Create)),
                new("Join friend", Open: () => FriendsPopup("Join friend")),
                new("Browse public lobbies", Open: BrowserPopup),
                new("Close"),
            }));
        }

        int riders = _coordinator.Rows.Length;
        bool isFull = riders >= SteamLobby.MaxMembers;
        var buttons = new List<PopupButton>
        {
            new("Players", Open: PlayersPopup),
            new("Invite friends", Open: () => FriendsPopup("Invite friends"), IsLocked: isFull || !_lobby.IsInLobby),
            new("Lobby rules", Open: RulesPopup),
        };
        if (IsOwner) buttons.Add(new PopupButton("Lobby access", Open: AccessPopup));

        buttons.Add(new PopupButton("Leave lobby", Open: LeavePopup));
        buttons.Add(new PopupButton("Close"));

        string chatKey = GameKeys.DescribeKey(_settings.ChatKey, _settings.ChatControllerKey);
        return new Popup("Together", $"{riders}/{SteamLobby.MaxMembers} riders", WithInvite(buttons.ToArray()),
            Aside: $"{chatKey} chat");
    }

    private Popup LeavePopup() => new("Leave lobby?", string.Empty, new PopupButton[]
    {
        new("Leave", RunAndClose(_leaveLobby)),
        new("Back"),
    });

    private Popup ResetPopup() => new("Reset results?", string.Empty, new PopupButton[]
    {
        new("Reset", RunAndClose(_coordinator.ResetWins)),
        new("Back"),
    });

    private PopupButton[] WithInvite(PopupButton[] buttons) => _lobby.Inviter is { } inviter
        ? buttons.Prepend(new PopupButton($"Join {inviter}'s lobby", RunAndClose(_lobby.AcceptInvite),
            IsHighlighted: true)).ToArray()
        : buttons;

    private Popup RulesPopup()
    {
        bool isHost = _session?.IsHost ?? true;
        LobbyRules rules = isHost ? _settings.Rules : _lobby.CurrentRules;

        PopupButton Toggle(string label, bool isOn, Func<LobbyRules, LobbyRules> flip)
        {
            Action change = () => _settings.SetRules(flip(_settings.Rules));
            return new PopupButton(label, change, IsLocked: !isHost, Value: isOn ? "On" : "Off", Step: _ => change());
        }

        PopupButton Choice(string label, string value, bool isOff, Func<LobbyRules, int, LobbyRules> next)
        {
            Action<int> change = step => _settings.SetRules(next(_settings.Rules, step));
            return new PopupButton(label, () => change(1), IsLocked: !isHost || isOff, Value: value, Step: change);
        }

        PopupButton Seconds(string label, int seconds, bool isOff, Func<LobbyRules, int, LobbyRules> next) =>
            Choice(label, LobbyRules.DescribeSeconds(seconds), isOff, next);

        var buttons = new List<PopupButton>
        {
            Toggle("Kicks", rules.KickOffBike, current => current with { KickOffBike = !current.KickOffBike }),
            Seconds("Kick cooldown", rules.KickCooldownSeconds, !rules.KickOffBike, (current, step) =>
                current with { KickCooldownSeconds = LobbyRules.Cooldowns.Next(current.KickCooldownSeconds, step) }),
            Toggle("Bananas", rules.Bananas, current => current with { Bananas = !current.Bananas }),
            Seconds("Banana cooldown", rules.BananaCooldownSeconds, !rules.Bananas, (current, step) =>
                current with
                {
                    BananaCooldownSeconds = LobbyRules.Cooldowns.Next(current.BananaCooldownSeconds, step),
                }),
            Choice("Banana limit", LobbyRules.DescribeBananaLimit(rules.BananaLimit), !rules.Bananas, (current, step) =>
                current with { BananaLimit = LobbyRules.BananaLimits.Next(current.BananaLimit, step) }),
        };

        if (_session is { IsHost: true })
        {
            buttons.Add(new PopupButton("Reset results", Open: ResetPopup, IsLocked: !_coordinator.CanResetWins));
        }

        buttons.Add(new PopupButton("Back"));
        return new Popup("Lobby rules", isHost ? string.Empty : "Set by the host", buttons.ToArray());
    }

    private Popup AccessPopup()
    {
        LobbyAccess access = _lobby.Access;
        var buttons = new List<PopupButton>
        {
            new("Visibility", () => _lobby.SetAccess(NextAccess(access, 1)),
                Value: DescribeAccess(access), Step: step => _lobby.SetAccess(NextAccess(access, step))),
        };
        bool isPublic = access == LobbyAccess.Public;
        string password = _lobby.HasPassword ? "On" : "Off";

        buttons.Add(new PopupButton("Password", IsLocked: !isPublic, Value: isPublic ? password : "Public only",
            Submit: _lobby.SetPassword));
        buttons.Add(new PopupButton("Copy join link", CopyJoinLink));
        buttons.Add(new PopupButton("Back"));
        return new Popup("Lobby access", string.Empty, buttons.ToArray());
    }

    private void CopyJoinLink()
    {
        GUIUtility.systemCopyBuffer = _lobby.JoinLink;
        Notifications.Show("Join link copied");
    }

    private Popup BrowserPopup()
    {
        if (_lobbySearch.HasElapsed()) _lobby.FindPublicLobbies(found => _publicLobbies = found);

        PopupEntry[] entries = _publicLobbies.Select(found => new PopupEntry(
                found.Id,
                found.Host,
                $"{found.Riders}/{found.MaxRiders}{(found.HasPassword ? ", locked" : string.Empty)}",
                false,
                () => PublicLobbyPopup(found)))
            .ToArray();
        return new Popup("Public lobbies", string.Empty, Array.Empty<PopupButton>(), entries,
            Empty: "None available");
    }

    private Popup PublicLobbyPopup(PublicLobby found)
    {
        string subtitle = found.Page.Length > 0 ? found.Page : $"{found.Riders}/{found.MaxRiders} riders";
        return new Popup($"{found.Host}'s lobby", subtitle, new PopupButton[]
        {
            new("Join", RunAndClose(() => _lobby.Join(found.Id))),
            new("Back"),
        });
    }

    private void UpdatePassword()
    {
        if (_passwordAsk is not { } ask || !IsAllowed) return;

        _passwordAsk = null;
        GameUi.Window.Open(() => PasswordPopup(ask.Lobby, ask.Host, ask.IsWrong));
    }

    private Popup PasswordPopup(SteamId lobbyId, string host, bool isWrong) => new(
        $"{host}'s lobby",
        isWrong ? "Wrong password" : "Password required",
        new PopupButton[]
        {
            new("Password", Value: string.Empty, IsMasked: true, Submit: typed =>
            {
                GameUi.Window.Close();
                _lobby.Join(lobbyId, typed);
            }),
            new("Cancel"),
        });

    private Popup PlayersPopup()
    {
        PopupEntry[] entries = _coordinator.Rows
            .OrderByDescending(rider => rider.IsLocal)
            .Select(rider => new PopupEntry(
                rider.RiderId,
                rider.Name,
                _chat.IsMuted(rider.RiderId) ? "Muted" : LobbyList.Describe(rider.Status),
                rider.IsHost,
                () => RiderPopup(rider.RiderId),
                IsSeparated: rider.IsLocal))
            .ToArray();
        return new Popup("Players", string.Empty, Array.Empty<PopupButton>(), entries, Empty: "Only you");
    }

    private Popup RiderPopup(SteamId riderId)
    {
        LobbyRow rider = _coordinator.Rows.FirstOrDefault(row => row.RiderId == riderId);
        string name = rider.Name ?? SteamUsers.ReadName(riderId);
        var buttons = new List<PopupButton> { new("Steam profile", () => SteamLobby.ShowProfile(riderId)) };

        if (rider.IsLocal)
        {
            Action switchRole = () => _coordinator.SetSpectator(!_coordinator.IsSpectator);
            string role = _coordinator.IsSpectator ? "Spectator" : "Rider";

            buttons.Add(new PopupButton("Role", switchRole, Value: role, Step: _ => switchRole()));
        }
        else
        {
            bool isMuted = _chat.IsMuted(riderId);

            buttons.Add(new PopupButton(isMuted ? "Unmute" : "Mute", () => _chat.ToggleMute(riderId)));

            if (IsOwner && _lobby.Contains(riderId))
            {
                buttons.Add(new PopupButton("Make host", () => _lobby.HandOver(riderId)));
                buttons.Add(new PopupButton("Remove from lobby", Open: () => RemovePopup(riderId, name)));
            }
        }

        buttons.Add(new PopupButton("Back"));
        return new Popup(name, LobbyList.Describe(rider.Status), buttons.ToArray(), Profile: riderId);
    }

    private Popup RemovePopup(SteamId riderId, string name) => new($"Remove {name}?", "They can rejoin later",
        new PopupButton[]
        {
            new("Remove", () =>
            {
                _removeRider(riderId);
                GameUi.Window.Back(RemoveDepth);
            }),
            new("Cancel"),
        });

    private Popup FriendsPopup(string title)
    {
        SteamId current = _lobby.CurrentLobbyId;
        var entries = new List<PopupEntry>();
        string group = string.Empty;

        foreach (SteamFriend friend in _friends)
        {
            (string friendGroup, Color tint) = GroupOf(friend);
            if (friendGroup != group) entries.Add(PopupEntry.Header(friendGroup, tint));

            group = friendGroup;

            entries.Add(new PopupEntry(
                friend.Id,
                friend.Name,
                DescribeFriend(friend, current),
                false,
                () => FriendPopup(friend.Id),
                Tint: tint));
        }

        return new Popup(title, string.Empty, Array.Empty<PopupButton>(), entries.ToArray(),
            Empty: "No Steam friends found");
    }

    private Popup FriendPopup(SteamId friendId)
    {
        SteamFriend friend = _friends.FirstOrDefault(entry => entry.Id == friendId);
        SteamId current = _lobby.CurrentLobbyId;
        bool isHere = friend.LobbyId.Value != 0 && friend.LobbyId == current;
        bool hasLobby = friend.LobbyId.Value != 0 && !isHere;
        var buttons = new List<PopupButton>();
        if (hasLobby) buttons.Add(new PopupButton("Join lobby", RunAndClose(() => _lobby.Join(friend.LobbyId))));

        if (!isHere) buttons.Add(new PopupButton("Invite", () => InviteFriend(friendId)));

        buttons.Add(new PopupButton("Steam profile", () => SteamLobby.ShowProfile(friendId)));
        buttons.Add(new PopupButton("Back"));

        string name = friend.Name ?? SteamUsers.ReadName(friendId);
        return new Popup(name, DescribeFriend(friend, current), buttons.ToArray(), Profile: friendId);
    }

    private void InviteFriend(SteamId friendId)
    {
        _lobby.Invite(friendId);
        if (_session is not { IsHost: false, IsOpen: true } session) return;

        session.Send(new InvitedMessage(friendId));
    }
}
