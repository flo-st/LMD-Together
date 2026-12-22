using System.Text;
using LmdTogether.Game;
using LmdTogether.Steam;
using LmdTogether.Views;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Multiplayer;

internal readonly record struct ChatLine(SteamId Sender, string Name, string Text, bool IsNotice, float At);

internal sealed class Chat
{
    public const int MaxLength = 200;
    public const int MaxLines = 50;

    private const float MenuShownSeconds = 12f;
    private const float LevelShownSeconds = 6f;
    private const int MenuShownLines = 3;
    private const int LevelShownLines = 2;
    private const string InputHolder = "Chat";

    private readonly List<ChatLine> _lines = new();
    private readonly HashSet<SteamId> _muted = new();
    private readonly HashSet<SteamId> _removed = new();
    private readonly ChatInput _input = new();

    private bool _isInLobby;
    private int _typingSince;
    private int _scroll;

    public IReadOnlyList<ChatLine> Lines => _lines;
    public bool IsTyping { get; private set; }

    public static string Clean(string text)
    {
        var cleaned = new StringBuilder(Math.Min(text.Length, MaxLength));

        foreach (char character in text)
        {
            if (cleaned.Length >= MaxLength) break;

            if (char.IsControl(character)) continue;

            cleaned.Append(character);
        }

        return SteamUsers.Defuse(cleaned.ToString().Trim());
    }

    public bool TryAdd(SteamId sender, string name, string text, float now, bool isMuted)
    {
        string cleaned = Clean(text);
        if (isMuted || cleaned.Length == 0) return false;

        Add(new ChatLine(sender, name, cleaned, false, now));
        return true;
    }

    public void AddNotice(string text, float now) => Add(new ChatLine(default, string.Empty, Clean(text), true, now));

    public int CountRecent(float now, float seconds)
    {
        var count = 0;

        for (int index = _lines.Count - 1; index >= 0 && now - _lines[index].At <= seconds; index--)
        {
            count++;
        }

        return count;
    }

    public bool IsMuted(SteamId rider) => _muted.Contains(rider);

    public void ToggleMute(SteamId rider)
    {
        if (!_muted.Remove(rider)) _muted.Add(rider);
        Notifications.Show($"{SteamUsers.ReadName(rider)} {(_muted.Contains(rider) ? "muted" : "unmuted")}");
    }

    public void Open()
    {
        if (!_isInLobby || IsTyping) return;

        IsTyping = true;
        _typingSince = Time.frameCount;

        _input.Clear();
        TextTyping.Start();

        _scroll = 0;

        InputPause.Hold(InputHolder);
        Ui.PlaySelectSound();
    }

    public void OpenOnController(SteamLobby lobby)
    {
        if (!_isInLobby || IsTyping) return;

        bool isShown = lobby.ShowKeyboard(text =>
        {
            if (text is not null) Send(lobby, text);
        });
        if (!isShown) Open();
    }

    public void Close()
    {
        if (IsTyping) Ui.PlaySelectSound();

        IsTyping = false;

        _input.Clear();
        InputPause.Release(InputHolder);
    }

    public void Update(SteamLobby lobby, bool isInLobby)
    {
        _isInLobby = isInLobby;
        if (IsTyping && !isInLobby) Close();

        if (IsTyping && Time.frameCount > _typingSince) ReadTyping(lobby);

        float now = Time.unscaledTime;
        bool isRiding = Level.IsInLevel && !Level.IsPauseOpen;
        float seconds = isRiding ? LevelShownSeconds : MenuShownSeconds;
        int limit = isRiding ? LevelShownLines : MenuShownLines;
        int shown = isInLobby ? Math.Min(limit, CountRecent(now, seconds)) : 0;
        string send = GameKeys.Join(GameKeys.DescribeKey(KeyCode.Return, KeyCode.JoystickButton0), "SEND");
        string cancel = GameKeys.Join(GameKeys.DescribeKey(KeyCode.Escape, KeyCode.JoystickButton1), "CANCEL");
        string prompt = GameKeys.Join(send, cancel, "   ");
        var typing = new ChatTyping(_input.Text, _input.Cursor, _input.SelectionStart, _input.SelectionEnd);

        var state = new ChatState(_lines, shown, IsTyping, typing, _scroll, now, seconds, Level.IsInLevel, prompt);
        GameUi.Chat?.Show(state);
    }

    public void Receive(SteamId sender, string text)
    {
        string name = Clean(SteamUsers.ReadName(sender));
        TryAdd(sender, name, text, Time.unscaledTime, IsMuted(sender));
    }

    public void NoteJoined(SteamId rider)
    {
        _removed.Remove(rider);
        AddMemberNotice(rider, "joined");
    }

    public void NoteLeft(SteamId rider)
    {
        if (!_removed.Contains(rider)) AddMemberNotice(rider, "left");
    }

    public void NoteRemoved(SteamId rider)
    {
        AddMemberNotice(rider, "was removed");
        _removed.Add(rider);
    }

    public void Forget()
    {
        _lines.Clear();
        _removed.Clear();
        Close();
    }

    private void ReadTyping(SteamLobby lobby)
    {
        switch (TextTyping.Read(_input, canCopy: true))
        {
            case TypingResult.Cancel:
                Close();
                return;
            case TypingResult.Submit:
                string typed = _input.Text;

                Close();
                Send(lobby, typed);
                return;
        }

        int maxScroll = Math.Max(0, _lines.Count - ChatView.MaxRows);
        _scroll = Math.Clamp(_scroll + ReadScroll(), 0, maxScroll);
    }

    private static int ReadScroll()
    {
        float wheel = Input.mouseScrollDelta.y;
        if (wheel > 0f || Input.GetKeyDown(KeyCode.PageUp)) return 1;

        if (wheel < 0f || Input.GetKeyDown(KeyCode.PageDown)) return -1;

        return -InputPause.ReadDpad();
    }

    private void Send(SteamLobby lobby, string text)
    {
        string cleaned = Clean(text);
        if (cleaned.Length == 0) return;

        if (!lobby.SendChat(cleaned)) Receive(lobby.LocalId, cleaned);
    }

    private void AddMemberNotice(SteamId rider, string what) =>
        AddNotice($"{Clean(SteamUsers.ReadName(rider))} {what}", Time.unscaledTime);

    private void Add(ChatLine line)
    {
        _lines.Add(line);
        if (_lines.Count > MaxLines) _lines.RemoveAt(0);
    }
}
