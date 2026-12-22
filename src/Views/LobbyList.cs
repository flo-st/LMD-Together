using Il2CppTMPro;
using LmdTogether.Game;
using Steamworks;
using UnityEngine;
using UnityEngine.UI;

namespace LmdTogether.Views;

internal enum RiderStatus
{
    NotReady,
    Ready,
    Busy,
    Following,
    Riding,
    Connecting,
    Locked,
    Problem,
    Spectating,
}

internal readonly record struct LobbyRow(
    SteamId RiderId,
    string Name,
    int Wins,
    bool IsHost,
    bool IsLocal,
    RiderStatus Status);

internal sealed record LobbyCard(
    LobbyRow[] Rows,
    int MaxRiders,
    string Title,
    string Detail,
    string Prompt,
    string WindowPrompt)
{
    public bool Matches(LobbyCard other) =>
        Rows.AsSpan().SequenceEqual(other.Rows) &&
        MaxRiders == other.MaxRiders &&
        Title == other.Title &&
        Detail == other.Detail &&
        Prompt == other.Prompt &&
        WindowPrompt == other.WindowPrompt;
}

internal readonly record struct BarSlot(float LeftRoom, float RightRoom, float CenterY);

internal sealed class LobbyList
{
    private const float PanelBottom = 144f;
    private const float PanelWidth = 440f;
    private const float HeaderHeight = 34f;
    private const float RowHeight = 40f;
    private const float RowGap = 2f;
    private const float FooterHeight = 74f;
    private const float Inset = 10f;
    private const float CellWidth = 52f;
    private const float StatusWidth = 124f;
    private const float StatusScale = 0.8f;
    private const float CrownSize = 20f;
    private const float CrownGap = 6f;
    private const float TitleScale = 1.15f;
    private const float DetailScale = 0.8f;
    private const float CountGap = 8f;

    private const float BarPromptGap = 24f;
    private const float BarLeft = 400f;
    private const float BarRight = 400f;
    private const string ReadyWord = " Ready up";
    private const string UnreadyWord = " Unready";
    private const float BarHeight = 46f;
    private const float BarPadding = 12f;
    private const float BarGap = 14f;
    private const float BarAvatar = 32f;
    private const float BarAvatarGap = 12f;
    private const float TightAvatarGap = 8f;
    private const int TightFrom = 7;
    private const float BadgeSize = 24f;
    private const float BadgeIconSize = 18f;
    private const float FrameWidth = 2f;

    private static readonly Color BadgeColor = new(0.04f, 0.04f, 0.05f, 1f);

    private readonly TextMeshProUGUI _style;
    private readonly Panel _panel;
    private readonly Bar _bar;

    public LobbyList(Transform root, TextMeshProUGUI style)
    {
        _style = style;
        _panel = new Panel(this, root);
        _bar = new Bar(this, root);
    }

    public void UseSprites(TMP_SpriteAsset atlas)
    {
        _panel.Heading.Text.spriteAsset = atlas;
        _panel.Prompt.Text.spriteAsset = atlas;
        _bar.Heading.Text.spriteAsset = atlas;
        _bar.Prompt.Text.spriteAsset = atlas;
    }

    public bool IsPromptOver(Vector2 mouse)
    {
        bool isOver = _panel.Prompt.IsOver(mouse) || _bar.Prompt.IsOver(mouse);
        _panel.Prompt.ShowHover(isOver);
        _bar.Prompt.ShowHover(isOver);
        return isOver;
    }

    public bool IsOver(Vector2 mouse)
    {
        bool isOver = _panel.Heading.IsOver(mouse) || _bar.Heading.IsOver(mouse);
        _panel.Heading.ShowHover(isOver);
        _bar.Heading.ShowHover(isOver);
        return isOver;
    }

    public void Show(LobbyCard? card, bool isPanelShown, bool isBarShown, BarSlot slot, float alpha)
    {
        _panel.SetAlpha(alpha);
        _bar.SetAlpha(alpha);
        _panel.Show(card, isPanelShown && card is not null);
        _bar.Show(card, isBarShown && card is not null, slot);
    }

    public static string Describe(RiderStatus status) => StatusOf(status).Text;

    private static (Icon Icon, Color Color, string Text) StatusOf(RiderStatus status) => status switch
    {
        RiderStatus.Ready => (Icon.Check, Ui.Orange, "Ready"),
        RiderStatus.Busy => (Icon.Busy, Color.white, "Selecting"),
        RiderStatus.Following => (Icon.Follow, Color.white, "Following"),
        RiderStatus.Riding => (Icon.Bicycle, Ui.Blue, "Riding"),
        RiderStatus.Connecting => (Icon.Connecting, Ui.Dim, "Joining"),
        RiderStatus.Locked => (Icon.Lock, Ui.Red, "Locked"),
        RiderStatus.Problem => (Icon.Warning, Ui.Red, "Blocked"),
        RiderStatus.Spectating => (Icon.Eye, Color.white, "Spectating"),
        _ => (Icon.Dot, Ui.Dim, "Not ready"),
    };

    private TextMeshProUGUI Text(Transform parent, TextAlignmentOptions alignment, float scale = 1f) =>
        Ui.CreateLabel(parent, _style, alignment, _style.fontSize * scale);

    private sealed class Heading
    {
        private readonly RectTransform _button;

        public Heading(LobbyList owner, Transform parent)
        {
            _button = Ui.CreateBox(parent, "Button");
            Text = owner.Text(parent, TextAlignmentOptions.MidlineLeft);
            Text.overflowMode = TextOverflowModes.Overflow;
            Count = owner.Text(parent, TextAlignmentOptions.MidlineLeft);
            Count.overflowMode = TextOverflowModes.Overflow;
            Count.color = Ui.Dim;
        }

        public TextMeshProUGUI Text { get; }
        public TextMeshProUGUI Count { get; }

        public bool IsOver(Vector2 mouse) => Ui.IsOver(_button, mouse);

        public void ShowHover(bool isOver)
        {
            Color count = isOver ? Ui.Green : Ui.Dim;
            Color text = isOver ? Ui.Green : Color.white;
            if (Count.color != count) Count.color = count;

            if (Text.color != text) Text.color = text;
        }

        public float Show(LobbyCard card, float x, float height)
        {
            string title = GameKeys.Join(card.WindowPrompt, "LOBBY");
            Text.text = title;
            float titleWidth = Text.GetPreferredValues(title).x;
            Ui.Pin(Text.rectTransform, 0f, x, titleWidth, height);

            Count.text = $"{card.Rows.Length}/{card.MaxRiders}";
            float countWidth = Count.GetPreferredValues(Count.text).x;
            float width = titleWidth + CountGap + countWidth;
            Ui.Pin(Count.rectTransform, 0f, x + titleWidth + CountGap, countWidth, height);
            Ui.Pin(_button, 0f, x, width, height);
            return x + width;
        }
    }

    private sealed class Prompt
    {
        private bool _hasText;

        public Prompt(LobbyList owner, Transform parent)
        {
            Text = owner.Text(parent, TextAlignmentOptions.MidlineRight);
            Text.overflowMode = TextOverflowModes.Overflow;
        }

        public TextMeshProUGUI Text { get; }

        public bool IsOver(Vector2 mouse) => _hasText && Ui.IsOver(Text.rectTransform, mouse);

        public void ShowHover(bool isOver)
        {
            Color color = isOver ? Ui.Green : Color.white;
            if (Text.color != color) Text.color = color;
        }

        public float Show(string prompt)
        {
            Text.text = prompt;
            _hasText = prompt.Length > 0;
            return _hasText ? Text.GetPreferredValues(prompt).x : 0f;
        }
    }

    private sealed class Panel
    {
        private readonly LobbyList _owner;
        private readonly RectTransform _rect;
        private readonly RectTransform _header;
        private readonly List<Row> _rows = new();
        private readonly RectTransform _footer;
        private readonly TextMeshProUGUI _title;
        private readonly TextMeshProUGUI _detail;
        private readonly CanvasGroup _fade;

        private LobbyCard? _shown;

        public Panel(LobbyList owner, Transform root)
        {
            _owner = owner;
            _rect = Ui.CreateBox(root, "Lobby panel");
            Ui.Anchor(_rect, new Vector2(1f, 0f), new Vector2(1f, 0f));
            _rect.anchoredPosition = new Vector2(0f, PanelBottom);

            _header = Ui.CreateBox(_rect, "Header");
            Ui.AddBar(_header);
            Heading = new Heading(owner, _header);

            RawImage trophy = Ui.CreateIcon(_header, "Wins", CrownSize);
            trophy.texture = Icons.Get(Icon.Trophy);
            trophy.color = Ui.Dim;
            trophy.enabled = trophy.texture != null;
            Ui.Pin(trophy.rectTransform, 1f, -(StatusWidth + (CellWidth - CrownSize) / 2f), CrownSize, CrownSize);

            _footer = Ui.CreateBox(_rect, "Footer");
            Ui.AddBar(_footer);

            _title = owner.Text(_footer, TextAlignmentOptions.MidlineLeft, TitleScale);
            Ui.PinTop(_title.rectTransform, 0f, Inset + 2f, -6f, PanelWidth - 2f * Inset, 34f);

            _detail = owner.Text(_footer, TextAlignmentOptions.MidlineLeft, DetailScale);
            _detail.color = Ui.Dim;
            Prompt = new Prompt(owner, _footer);
            _fade = Ui.GetOrAddCanvasGroup(_rect);

            _rect.gameObject.SetActive(false);
        }

        public Heading Heading { get; }
        public Prompt Prompt { get; }

        public void SetAlpha(float alpha) => Ui.SetAlpha(_fade, alpha);

        public void Show(LobbyCard? card, bool isShown)
        {
            Ui.SetActive(_rect, isShown);
            if (!isShown || card is null) return;

            for (var index = 0; index < card.Rows.Length && index < _rows.Count; index++)
            {
                _rows[index].ShowAvatar(card.Rows[index]);
            }

            if (_shown is not null && _shown.Matches(card)) return;

            _shown = card;
            Layout(card);
        }

        private void Layout(LobbyCard card)
        {
            Ui.PinTop(_header, 1f, 0f, 0f, PanelWidth, HeaderHeight);
            Heading.Show(card, Inset, HeaderHeight);

            float y = -(HeaderHeight + RowGap);

            while (_rows.Count < card.Rows.Length)
            {
                _rows.Add(new Row(_owner, _rect));
            }

            for (var index = 0; index < _rows.Count; index++)
            {
                bool isUsed = index < card.Rows.Length;
                _rows[index].SetActive(isUsed);
                if (!isUsed) continue;

                _rows[index].Show(card.Rows[index], y, RowHeight);

                y -= RowHeight + RowGap;
            }

            Ui.PinTop(_footer, 1f, 0f, y, PanelWidth, FooterHeight);

            _title.text = card.Title;
            float promptWidth = Prompt.Show(card.Prompt);

            Ui.PinTop(Prompt.Text.rectTransform, 1f, -Inset, -38f, promptWidth, 30f);

            _detail.text = card.Detail;
            float detailWidth = PanelWidth - 2f * Inset - (promptWidth > 0f ? promptWidth + 12f : 0f);

            Ui.PinTop(_detail.rectTransform, 0f, Inset + 2f, -38f, detailWidth, 30f);

            y -= FooterHeight;

            var size = new Vector2(PanelWidth, -y);
            if (_rect.sizeDelta != size) _rect.sizeDelta = size;
        }
    }

    private sealed class Row
    {
        private readonly RectTransform _rect;
        private readonly AvatarView _avatar;
        private readonly TextMeshProUGUI _name;
        private readonly RawImage _crown;
        private readonly TextMeshProUGUI _wins;
        private readonly TextMeshProUGUI _status;

        public Row(LobbyList owner, Transform parent)
        {
            _rect = Ui.CreateBox(parent, "Rider");
            Ui.AddBar(_rect);
            _avatar = new AvatarView(_rect, RowHeight - 6f);
            _name = owner.Text(_rect, TextAlignmentOptions.MidlineLeft);
            _crown = Ui.CreateIcon(_rect, "Crown", CrownSize);
            _crown.texture = Icons.Get(Icon.Crown);
            _crown.color = Ui.Orange;
            _wins = owner.Text(_rect, TextAlignmentOptions.Midline);
            _status = owner.Text(_rect, TextAlignmentOptions.MidlineLeft, StatusScale);
        }

        public void SetActive(bool isActive) => Ui.SetActive(_rect, isActive);

        public void ShowAvatar(LobbyRow row) => _avatar.Show(row.RiderId);

        public void Show(LobbyRow row, float y, float height)
        {
            Ui.PinTop(_rect, 1f, 0f, y, PanelWidth, height);
            _name.color = Ui.NameColor(row.IsLocal);

            float avatarSize = height - 6f;

            Ui.Pin(_avatar.Rect, 0f, 6f, avatarSize, avatarSize);
            _avatar.Show(row.RiderId);

            float nameX = 6f + avatarSize + 10f;
            float cells = StatusWidth + CellWidth;
            float nameRoom = PanelWidth - nameX - cells - 8f - (row.IsHost ? CrownGap + CrownSize : 0f);
            _name.text = row.Name;
            Ui.Pin(_name.rectTransform, 0f, nameX, nameRoom, height);

            float nameWidth = Math.Min(_name.GetPreferredValues(row.Name).x, nameRoom);

            Ui.Pin(_crown.rectTransform, 0f, nameX + nameWidth + CrownGap, CrownSize, CrownSize);
            _crown.enabled = row.IsHost && _crown.texture != null;

            _wins.text = row.Wins.ToString();
            Ui.Pin(_wins.rectTransform, 1f, -StatusWidth, CellWidth, height);

            (_, Color color, string text) = StatusOf(row.Status);
            _status.text = text.ToUpperInvariant();
            _status.color = color;
            Ui.Pin(_status.rectTransform, 1f, -6f, StatusWidth - 12f, height);
        }
    }

    private sealed class Bar
    {
        private readonly RectTransform _rect;
        private readonly List<Chip> _chips = new();
        private readonly TextMeshProUGUI _title;
        private readonly CanvasGroup _fade;

        private LobbyCard? _shown;
        private float _width;
        private float _leftRoom;
        private float _rightRoom;

        public Bar(LobbyList owner, Transform root)
        {
            _rect = Ui.CreateBox(root, "Lobby bar");
            Ui.Anchor(_rect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f));

            Image background = Ui.CreateImage(_rect, "Background", null);
            background.color = Ui.BarColor;
            Ui.Stretch(background.rectTransform);

            Heading = new Heading(owner, _rect);
            _title = owner.Text(_rect, TextAlignmentOptions.MidlineRight);
            Prompt = new Prompt(owner, _rect);
            _fade = Ui.GetOrAddCanvasGroup(_rect);

            _rect.gameObject.SetActive(false);
        }

        public Heading Heading { get; }
        public Prompt Prompt { get; }

        public void SetAlpha(float alpha) => Ui.SetAlpha(_fade, alpha);

        public void Show(LobbyCard? card, bool isShown, BarSlot slot)
        {
            Ui.SetActive(_rect, isShown);
            if (!isShown || card is null) return;

            for (var index = 0; index < card.Rows.Length && index < _chips.Count; index++)
            {
                _chips[index].ShowAvatar(card.Rows[index]);
            }

            float left = slot.LeftRoom - BarPromptGap;
            float right = slot.RightRoom - BarPromptGap;
            bool isNewPage = _shown is null || _shown.Title != card.Title;
            _leftRoom = isNewPage ? left : Math.Min(_leftRoom, left);
            _rightRoom = isNewPage ? right : Math.Min(_rightRoom, right);
            left = Math.Min(_leftRoom, BarLeft);
            right = Math.Min(_rightRoom, BarRight);
            float width = left + right;
            var position = new Vector2(Mathf.Round((right - left) / 2f), Mathf.Round(slot.CenterY));
            if (_rect.anchoredPosition != position) _rect.anchoredPosition = position;

            if (_shown is not null && _shown.Matches(card) && Math.Abs(width - _width) < 1f) return;

            _shown = card;
            _width = width;

            Layout(card);
        }

        private void Layout(LobbyCard card)
        {
            float x = Heading.Show(card, BarPadding, BarHeight) + BarGap;

            while (_chips.Count < card.Rows.Length)
            {
                _chips.Add(new Chip(_rect));
            }

            float promptWidth = Prompt.Show(card.Prompt);

            Ui.Pin(Prompt.Text.rectTransform, 1f, -BarPadding, promptWidth, BarHeight);

            float otherWidth = Prompt.Text.GetPreferredValues(OtherReadyPrompt(card.Prompt)).x;
            float promptSlot = Math.Max(promptWidth, otherWidth);
            float titleEnd = BarPadding + (promptWidth > 0f ? promptSlot + BarGap : 0f);
            _title.text = card.Title;

            float gap = card.Rows.Length >= TightFrom ? TightAvatarGap : BarAvatarGap;
            float chipsWidth = card.Rows.Length * (BarAvatar + gap) - gap;
            float chipX = Math.Max(x, (_width - chipsWidth) / 2f);

            for (var index = 0; index < _chips.Count; index++)
            {
                bool isUsed = index < card.Rows.Length;
                _chips[index].SetActive(isUsed);
                if (!isUsed) continue;

                _chips[index].Show(card.Rows[index], chipX);

                chipX += BarAvatar + gap;
            }

            float chipsEnd = chipX - gap + BarGap;
            float titleRoom = Math.Max(0f, _width - chipsEnd - titleEnd);

            Ui.Pin(_title.rectTransform, 1f, -titleEnd, titleRoom, BarHeight);

            var size = new Vector2(_width, BarHeight);
            if (_rect.sizeDelta != size) _rect.sizeDelta = size;
        }

        private static string OtherReadyPrompt(string prompt)
        {
            if (prompt.EndsWith(UnreadyWord, StringComparison.Ordinal))
            {
                return prompt[..^UnreadyWord.Length] + ReadyWord;
            }

            if (prompt.EndsWith(ReadyWord, StringComparison.Ordinal)) return prompt[..^ReadyWord.Length] + UnreadyWord;

            return prompt;
        }
    }

    private sealed class Chip
    {
        private readonly RectTransform _rect;
        private readonly Image _frame;
        private readonly AvatarView _avatar;
        private readonly RawImage _crown;
        private readonly RawImage _badge;
        private readonly RawImage _status;

        public Chip(Transform parent)
        {
            _rect = Ui.CreateBox(parent, "Rider");
            Ui.Anchor(_rect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f));
            _rect.sizeDelta = new Vector2(BarAvatar, BarAvatar);
            _frame = Ui.CreateImage(_rect, "Frame", null);
            _frame.color = Ui.Orange;
            Ui.Pin(_frame.rectTransform, 0.5f, 0f, BarAvatar + 2f * FrameWidth, BarAvatar + 2f * FrameWidth);
            _avatar = new AvatarView(_rect, BarAvatar);
            Ui.Pin(_avatar.Rect, 0.5f, 0f, BarAvatar, BarAvatar);

            _crown = Ui.CreateIcon(_rect, "Crown", 16f);
            _crown.texture = Icons.Get(Icon.Crown);
            _crown.color = Ui.Orange;
            Ui.Anchor(_crown.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 0f));
            _crown.rectTransform.anchoredPosition = new Vector2(0f, 1f);

            _badge = Ui.CreateIcon(_rect, "Badge", BadgeSize);
            _badge.texture = Icons.Get(Icon.Dot);
            _badge.color = BadgeColor;
            _badge.uvRect = new Rect(0.3f, 0.3f, 0.4f, 0.4f);
            PlaceBadge(_badge.rectTransform);

            _status = Ui.CreateIcon(_rect, "Status", BadgeIconSize);
            PlaceBadge(_status.rectTransform);
        }

        public void SetActive(bool isActive) => Ui.SetActive(_rect, isActive);

        public void ShowAvatar(LobbyRow row) => _avatar.Show(row.RiderId);

        public void Show(LobbyRow row, float x)
        {
            _rect.anchoredPosition = new Vector2(x, 0f);
            _avatar.Show(row.RiderId);

            _frame.enabled = row.IsLocal;
            _crown.enabled = row.IsHost && _crown.texture != null;

            bool hasBadge = row.Status is not (RiderStatus.NotReady or RiderStatus.Busy);
            (Icon icon, Color color, _) = StatusOf(row.Status);
            _status.texture = Icons.Get(icon);
            _status.color = color;
            _status.enabled = hasBadge && _status.texture != null;
            _badge.enabled = hasBadge && _badge.texture != null;
        }

        private static void PlaceBadge(RectTransform rect)
        {
            Ui.Anchor(rect, new Vector2(1f, 0f), new Vector2(0.5f, 0.5f));
            rect.anchoredPosition = new Vector2(-3f, 3f);
        }
    }
}
