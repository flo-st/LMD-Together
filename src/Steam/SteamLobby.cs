using System.Security.Cryptography;
using System.Text;
using LmdTogether.Config;
using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Views;
using Steamworks;
using Steamworks.Data;
using UnityEngine;

namespace LmdTogether.Steam;

internal enum LobbyAccess
{
    Friends,
    InviteOnly,
    Public,
}

internal readonly record struct PublicLobby(
    SteamId Id,
    string Host,
    int Riders,
    int MaxRiders,
    string Page,
    bool HasPassword);

internal readonly record struct SteamFriend(SteamId Id, string Name, SteamId LobbyId, bool IsPlaying, bool IsOnline);

internal sealed class SteamLobby
{
    private const uint LonelyMountainsAppId = 711540;

    public const int MaxMembers = 8;
    private const string VersionKey = "mod_version";
    private const string RulesKey = "rules";
    private const string RemovedKey = "removed";
    private const string InvitedKey = "invited";
    private const string PasswordKey = "password";
    private const string AccessKey = "access";
    private const string HostKey = "host";
    private const string PageKey = "page";
    private const int MaxInvited = 64;
    private const float MemberCheckSeconds = 1f;

    private readonly TogetherSettings _settings;
    private readonly Interval _memberCheck = new(MemberCheckSeconds);
    private readonly List<Func<bool>> _pendingTasks = new();
    private readonly HashSet<SteamId> _invited = new();
    private readonly List<SteamId> _pendingInvites = new();

    private Lobby? _lobby;
    private SteamId? _pendingJoin;
    private bool _isCreating;
    private Action<string?>? _keyboardDone;
    private SteamId _invitedTo;
    private string _inviter = string.Empty;
    private HashSet<SteamId> _members = new();
    private HashSet<SteamId> _removed = new();
    private string? _joinPassword;

    public SteamLobby(TogetherSettings settings, HarmonyLib.Harmony harmony)
    {
        _settings = settings;

        SteamPresence.Install(harmony);
        TryStartSteam();

        SteamMatchmaking.OnLobbyInvite += OnInvited;
        SteamFriends.OnGameLobbyJoinRequested += OnInviteAccepted;
        SteamFriends.OnGameRichPresenceJoinRequested += OnJoinRequested;
        SteamMatchmaking.OnLobbyMemberJoined += OnMemberChanged;
        SteamMatchmaking.OnLobbyMemberLeave += OnMemberChanged;
        SteamMatchmaking.OnLobbyMemberDisconnected += OnMemberChanged;
        SteamMatchmaking.OnChatMessage += OnChatMessage;
        SteamUtils.OnGamepadTextInputDismissed += OnKeyboardClosed;
    }

    public event Action? Entered;
    public event Action? Left;
    public event Action? OwnerChanged;
    public event Action<SteamId>? MemberJoined;
    public event Action<SteamId>? MemberLeft;
    public event Action? Removed;
    public event Action<SteamId, string>? ChatReceived;
    public event Action<SteamId, string, bool>? PasswordAsked;

    public bool IsSteamStarted => SteamClient.IsValid;
    public SteamId LocalId => IsSteamStarted ? SteamClient.SteamId : default;
    public bool IsInLobby => _lobby.HasValue;
    public SteamId CurrentLobbyId => _lobby?.Id ?? default;
    public SteamId OwnerId { get; private set; }
    public LobbyRules Rules { get; private set; }
    public LobbyRules CurrentRules => IsInLobby ? Rules : _settings.Rules;
    public IReadOnlyCollection<SteamId> Members => _members;
    public LobbyAccess Access { get; private set; }
    public bool HasPassword => _lobby is { } lobby && !string.IsNullOrEmpty(lobby.GetData(PasswordKey));

    public string JoinLink => _lobby is { } lobby
        ? $"steam://joinlobby/{SteamClient.AppId.Value}/{lobby.Id.Value}/{LocalId.Value}"
        : string.Empty;

    public string? Inviter => _inviter.Length > 0 ? _inviter : null;

    private bool IsOwner => _lobby is { } lobby && lobby.Owner.Id == LocalId;

    public bool TryStartSteam()
    {
        if (IsSteamStarted) return true;

        try
        {
            SteamClient.Init(LonelyMountainsAppId, asyncCallbacks: false);
            SteamNetworkingUtils.InitRelayNetworkAccess();
            SteamUsers.Install();
            Log.Info("Connected to Steam");
            return true;
        }
        catch (Exception error)
        {
            Log.Error($"Steam unavailable ({error.Message})");
            return false;
        }
    }

    public void SetAccess(LobbyAccess access)
    {
        if (_lobby is not { } lobby || !IsOwner) return;

        bool isSet = access switch
        {
            LobbyAccess.InviteOnly => lobby.SetPrivate(),
            LobbyAccess.Public => lobby.SetPublic(),
            _ => lobby.SetFriendsOnly(),
        };
        if (!isSet) return;

        Access = access;
        lobby.SetData(AccessKey, access.ToString());
        if (access != LobbyAccess.Public) SetPassword(string.Empty);

        Log.Info($"Lobby access set to {access}");
    }

    public void SetPassword(string password)
    {
        if (_lobby is not { } lobby || !IsOwner) return;

        string cleaned = Multiplayer.Chat.Clean(password);
        lobby.SetData(PasswordKey, cleaned.Length > 0 ? HashPassword(lobby.Id, cleaned) : string.Empty);
        Log.Info(cleaned.Length > 0 ? "Lobby password set" : "Lobby password off");
    }

    public void FindPublicLobbies(Action<List<PublicLobby>> done)
    {
        if (!IsSteamStarted) return;

        WhenDone(
            SteamMatchmaking.LobbyList
                .WithKeyValue(VersionKey, ModInfo.Version)
                .WithSlotsAvailable(1)
                .RequestAsync(),
            lobbies => done((lobbies ?? Array.Empty<Lobby>())
                .Where(found => _lobby?.Id != found.Id)
                .Select(found => new PublicLobby(
                    found.Id,
                    SteamUsers.Defuse(found.GetData(HostKey) ?? "?"),
                    found.MemberCount,
                    found.MaxMembers,
                    SteamUsers.Defuse(found.GetData(PageKey) ?? string.Empty),
                    !string.IsNullOrEmpty(found.GetData(PasswordKey))))
                .ToList()),
            error => Log.Warning($"Lobby search failed ({error.Message})"));
    }

    public void Publish(string page)
    {
        if (_lobby is not { } lobby || !IsOwner) return;

        string host = SteamUsers.ReadName(LocalId);
        if (lobby.GetData(HostKey) != host) lobby.SetData(HostKey, host);

        if (lobby.GetData(PageKey) != page) lobby.SetData(PageKey, page);
    }

    public bool Contains(SteamId rider) =>
        _lobby is { } lobby && !_removed.Contains(rider) && lobby.Members.Any(member => member.Id == rider);

    public void Remove(SteamId rider)
    {
        if (_lobby is not { } lobby || !IsOwner || rider == LocalId) return;

        _removed.Add(rider);
        if (_invited.Remove(rider)) WriteIds(lobby, InvitedKey, _invited);

        WriteIds(lobby, RemovedKey, _removed);
        Notifications.Show($"{SteamUsers.ReadName(rider)} was removed");
        Synchronize(lobby);
    }

    public void Create()
    {
        if (IsInLobby || _pendingJoin.HasValue || _isCreating)
        {
            Log.Info("Already in a lobby");
            return;
        }

        _isCreating = true;
        Log.Info("Creating lobby...");
        WhenDone(
            SteamMatchmaking.CreateLobbyAsync(MaxMembers),
            OnCreated,
            error =>
            {
                _isCreating = false;
                _pendingInvites.Clear();
                Log.Error($"Lobby creation failed ({error.Message})");
            });
    }

    public void Join(SteamId lobbyId, string? password = null)
    {
        if (!_settings.IsEnabled) return;

        if (_lobby?.Id == lobbyId)
        {
            Log.Info("Already in this lobby");
            return;
        }

        if (_pendingJoin.HasValue || _isCreating)
        {
            Log.Info("Already creating or joining a lobby");
            return;
        }

        var target = new Lobby(lobbyId);
        bool isKnown = !string.IsNullOrEmpty(target.GetData(VersionKey));
        if (isKnown && password is null && !CanEnter(target, null)) return;

        _pendingJoin = lobbyId;
        _joinPassword = password;

        Log.Info("Joining lobby...");

        WhenDone(
            target.Join(),
            result => OnJoined(lobbyId, target, result),
            error =>
            {
                _pendingJoin = null;
                Log.Error($"Join failed ({error.Message})");
                Notifications.Show("Couldn't join the lobby");
            });
    }

    public void AcceptInvite()
    {
        if (Inviter is null) return;

        _inviter = string.Empty;
        Join(_invitedTo);
    }

    public void JoinFromCommandLine()
    {
        if (!SteamPresence.TryReadLobby(Environment.CommandLine, out SteamId lobbyId)) return;

        Log.Info("Joining lobby from Steam invite");
        Join(lobbyId);
    }

    public List<SteamFriend> ListFriends() => SteamFriends.GetFriends()
        .Select(friend => new SteamFriend(
            friend.Id,
            SteamUsers.Defuse(friend.Name),
            friend.IsPlayingThisGame ? friend.GameInfo?.Lobby?.Id ?? default : default,
            friend.IsPlayingThisGame,
            friend.IsOnline))
        .OrderByDescending(friend => friend.LobbyId.Value != 0)
        .ThenByDescending(friend => friend.IsPlaying)
        .ThenByDescending(friend => friend.IsOnline)
        .ThenBy(friend => friend.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    public void Invite(SteamId friend)
    {
        if (_lobby is { } lobby)
        {
            SendInvite(lobby, friend);
            return;
        }

        if (!_pendingInvites.Contains(friend)) _pendingInvites.Add(friend);

        Create();
    }

    public bool SendChat(string text) => _lobby is { } lobby && lobby.SendChatString(text);

    public bool ShowKeyboard(Action<string?> done)
    {
        if (!SteamClient.IsValid) return false;

        bool isShown = SteamUtils.ShowGamepadTextInput(
            GamepadTextInputMode.Normal,
            GamepadTextInputLineMode.SingleLine,
            "Chat",
            Multiplayer.Chat.MaxLength,
            string.Empty);
        if (isShown) _keyboardDone = done;

        return isShown;
    }

    public static void ShowProfile(SteamId rider) => SteamFriends.OpenUserOverlay(rider, "steamid");

    public void HandOver(SteamId rider)
    {
        if (_lobby is not { } lobby || !IsOwner) return;

        lobby.Owner = new Friend(rider);
        Log.Info($"Host handed over to {SteamUsers.ReadName(rider)}");
    }

    public void AllowInvited(SteamId friend)
    {
        if (_lobby is not { } lobby || !IsOwner || _invited.Count >= MaxInvited || !_invited.Add(friend)) return;

        WriteIds(lobby, InvitedKey, _invited);
    }

    public void Leave()
    {
        _pendingJoin = null;
        LeaveCurrent();
    }

    public void Update()
    {
        if (!IsSteamStarted) return;

        SteamClient.RunCallbacks();

        for (var index = _pendingTasks.Count - 1; index >= 0; index--)
        {
            if (_pendingTasks[index]()) _pendingTasks.RemoveAt(index);
        }

        if (_lobby is { } lobby && _memberCheck.HasElapsed()) Synchronize(lobby);
    }

    private void LeaveCurrent()
    {
        if (_lobby is not { } lobby) return;

        lobby.Leave();

        _lobby = null;
        _members.Clear();
        _removed.Clear();
        ForgetAccess();

        SteamPresence.Clear();
        Log.Info("Left lobby");
        Left?.Invoke();
    }

    private void WhenDone<T>(Task<T> task, Action<T> onSuccess, Action<Exception> onFailure) =>
        _pendingTasks.Add(() =>
        {
            if (!task.IsCompleted) return false;

            if (task.IsCompletedSuccessfully) onSuccess(task.Result);
            else onFailure(task.Exception?.GetBaseException() ?? new OperationCanceledException());

            return true;
        });

    private void OnCreated(Lobby? created)
    {
        _isCreating = false;

        if (created is not { } lobby)
        {
            _pendingInvites.Clear();
            Log.Error("Steam couldn't create lobby");
            return;
        }

        bool isConfigured = lobby.SetFriendsOnly() &&
            lobby.SetJoinable(true) &&
            lobby.SetData(VersionKey, ModInfo.Version) &&
            lobby.SetData(RulesKey, _settings.Rules.Encode());

        if (!isConfigured)
        {
            _pendingInvites.Clear();
            lobby.Leave();
            Log.Error("Steam couldn't set up lobby");
            return;
        }

        Enter(lobby);

        foreach (SteamId friend in _pendingInvites)
        {
            SendInvite(lobby, friend);
        }

        _pendingInvites.Clear();
    }

    private void SendInvite(Lobby lobby, SteamId friend)
    {
        lobby.InviteFriend(friend);
        AllowInvited(friend);
        Notifications.Show($"Invited {SteamUsers.ReadName(friend)}");
    }

    private void OnJoined(SteamId requestedId, Lobby lobby, RoomEnter result)
    {
        if (_pendingJoin != requestedId)
        {
            if (result == RoomEnter.Success) lobby.Leave();
            return;
        }

        _pendingJoin = null;

        if (result != RoomEnter.Success)
        {
            Log.Error($"Steam refused join ({result})");
            Notifications.Show(DescribeRefusal(result));
            return;
        }

        if (!CanEnter(lobby, _joinPassword))
        {
            lobby.Leave();
            return;
        }

        LeaveCurrent();
        Enter(lobby);
    }

    private static string HashPassword(SteamId lobbyId, string password)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"LMD-Together:{lobbyId.Value}:{password}"));
        return Convert.ToHexString(hash, 0, 16);
    }

    private bool CanEnter(Lobby lobby, string? password)
    {
        string version = SteamUsers.Defuse(lobby.GetData(VersionKey) ?? string.Empty);

        if (version.Length == 0)
        {
            Notifications.Show("Couldn't join the lobby");
            return false;
        }

        if (version != ModInfo.Version)
        {
            Notifications.Show($"The lobby runs version {version}, you have {ModInfo.Version}");
            return false;
        }

        if (ReadRemoved(lobby).Contains(LocalId))
        {
            Log.Info("Can't join, the host removed you from this lobby");
            Notifications.Show("You can't join this lobby");
            return false;
        }

        string hash = lobby.GetData(PasswordKey) ?? string.Empty;
        if (hash.Length == 0 || ReadIds(lobby, InvitedKey).Contains(LocalId)) return true;

        if (password is not null && HashPassword(lobby.Id, Multiplayer.Chat.Clean(password)) == hash) return true;

        if (password is not null) Log.Info("Wrong lobby password");

        string host = SteamUsers.Defuse(lobby.GetData(HostKey) ?? "?");
        PasswordAsked?.Invoke(lobby.Id, host, password is not null);
        return false;
    }

    private static string DescribeRefusal(RoomEnter result) => result switch
    {
        RoomEnter.Full => "The lobby is full",
        RoomEnter.DoesntExist => "That lobby doesn't exist anymore",
        _ => "Couldn't join the lobby",
    };

    private void Enter(Lobby lobby)
    {
        _inviter = string.Empty;
        _removed = ReadRemoved(lobby);
        _lobby = lobby;
        _members = lobby.Members.Select(member => member.Id).Where(id => !_removed.Contains(id)).ToHashSet();
        OwnerId = lobby.Owner.Id;
        Rules = ReadRules(lobby);

        foreach (SteamId member in _members)
        {
            MarkPlayedWith(member);
        }

        Log.Info($"Joined {SteamUsers.ReadName(OwnerId)}'s lobby");
        Log.Info($"Lobby rules set to {Rules.Describe().ToLowerInvariant()}");
        SteamPresence.Show(lobby.Id, _members.Count);
        Entered?.Invoke();
    }

    private void Synchronize(Lobby lobby)
    {
        SynchronizeRules(lobby);

        _removed = ReadRemoved(lobby);

        if (_removed.Contains(LocalId))
        {
            Notifications.Show("You were removed from the lobby");
            Removed?.Invoke();
            return;
        }

        bool isOwnerChanged = TakeOwnerChange(lobby);
        if (IsOwner) ForgetRemovedWhoLeft(lobby);

        var current = lobby.Members.Select(member => member.Id)
            .Where(id => !_removed.Contains(id))
            .ToHashSet();

        var joined = current.Except(_members).ToList();
        var left = _members.Except(current).ToList();
        _members = current;
        if (joined.Count > 0 || left.Count > 0) SteamPresence.Show(lobby.Id, current.Count);

        foreach (SteamId id in joined)
        {
            Log.Info($"{SteamUsers.ReadName(id)} joined");
            MarkPlayedWith(id);
            MemberJoined?.Invoke(id);
        }

        foreach (SteamId id in left)
        {
            Log.Info($"{SteamUsers.ReadName(id)} left");
            MemberLeft?.Invoke(id);
        }

        if (!isOwnerChanged) return;

        Log.Info($"{SteamUsers.ReadName(OwnerId)} is now the host");
        OwnerChanged?.Invoke();
    }

    private bool TakeOwnerChange(Lobby lobby)
    {
        SteamId ownerId = lobby.Owner.Id;
        if (ownerId == OwnerId || ownerId.Value == 0) return false;

        OwnerId = ownerId;
        ForgetAccess();
        if (!IsOwner) return true;

        Access = ReadAccess(lobby);
        _invited.UnionWith(ReadIds(lobby, InvitedKey));

        return true;
    }

    private void ForgetAccess()
    {
        Access = LobbyAccess.Friends;
        _invited.Clear();
    }

    private void SynchronizeRules(Lobby lobby)
    {
        if (IsOwner)
        {
            string wanted = _settings.Rules.Encode();
            if (lobby.GetData(RulesKey) != wanted) lobby.SetData(RulesKey, wanted);
        }

        LobbyRules rules = ReadRules(lobby);
        if (rules == Rules) return;

        List<string> changes = rules.DescribeChanges(Rules);
        Rules = rules;

        foreach (string change in changes)
        {
            Notifications.Show(change);
        }
    }

    private void ForgetRemovedWhoLeft(Lobby lobby)
    {
        int forgotten = _removed.RemoveWhere(id => lobby.Members.All(member => member.Id != id));
        if (forgotten > 0) WriteIds(lobby, RemovedKey, _removed);
    }

    private static HashSet<SteamId> ReadRemoved(Lobby lobby) => ReadIds(lobby, RemovedKey);

    private static LobbyAccess ReadAccess(Lobby lobby)
    {
        bool isKnown = Enum.TryParse(lobby.GetData(AccessKey), out LobbyAccess access) && Enum.IsDefined(access);
        return isKnown ? access : LobbyAccess.Friends;
    }

    private static void WriteIds(Lobby lobby, string key, HashSet<SteamId> ids) =>
        lobby.SetData(key, string.Join(",", ids.Select(id => id.Value)));

    private static HashSet<SteamId> ReadIds(Lobby lobby, string key) => (lobby.GetData(key) ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(text => ulong.TryParse(text, out ulong value) ? new SteamId { Value = value } : default)
        .Where(id => id.Value != 0)
        .ToHashSet();

    private static LobbyRules ReadRules(Lobby lobby) => LobbyRules.Decode(lobby.GetData(RulesKey) ?? string.Empty);

    private static void MarkPlayedWith(SteamId rider)
    {
        if (rider != SteamClient.SteamId) SteamFriends.SetPlayedWith(rider);
    }

    private void OnInvited(Friend friend, Lobby lobby)
    {
        if (!_settings.IsEnabled || _lobby?.Id == lobby.Id) return;

        string inviter = SteamUsers.Defuse(friend.Name);
        _invitedTo = lobby.Id;
        _inviter = inviter;
        string key = GameKeys.DescribeKey(_settings.LobbyWindowKey, _settings.LobbyWindowControllerKey);
        Notifications.Show($"{inviter} invited you, {key} Multiplayer");
    }

    private void OnChatMessage(Lobby lobby, Friend sender, string text)
    {
        if (_lobby is { } current && current.Id == lobby.Id && !_removed.Contains(sender.Id))
        {
            ChatReceived?.Invoke(sender.Id, text);
        }
    }

    private void OnKeyboardClosed(bool isSubmitted)
    {
        Action<string?>? done = _keyboardDone;
        _keyboardDone = null;
        done?.Invoke(isSubmitted ? SteamUtils.GetEnteredGamepadText() : null);
    }

    private void OnMemberChanged(Lobby lobby, Friend member)
    {
        if (_lobby is { } current && current.Id == lobby.Id) Synchronize(current);
    }

    private void OnInviteAccepted(Lobby lobby, SteamId friendId)
    {
        Log.Info($"Accepted {SteamUsers.ReadName(friendId)}'s invite");
        Join(lobby.Id);
    }

    private void OnJoinRequested(Friend friend, string connect)
    {
        if (!SteamPresence.TryReadLobby(connect, out SteamId lobbyId)) return;

        Log.Info($"Joining {SteamUsers.ReadName(friend.Id)}'s lobby from the friends list");
        Join(lobbyId);
    }
}
