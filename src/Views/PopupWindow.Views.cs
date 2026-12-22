using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LmdTogether.Views;

internal sealed partial class PopupWindow
{
    private sealed class Page
    {
        private readonly Func<Popup> _build;

        private Popup? _built;
        private float _builtAt;

        public Page(Func<Popup> build)
        {
            _build = build;
        }

        public int Selected { get; set; }
        public int First { get; set; }

        public Popup Get()
        {
            float now = Time.unscaledTime;
            if (_built is not null && now - _builtAt < RefreshSeconds) return _built;

            _built = _build();
            _builtAt = now;
            return _built;
        }

        public void MarkStale() => _built = null;
    }

    private sealed class PopupView
    {
        private readonly Image _dim;
        private readonly RectTransform _box;
        private readonly TextMeshProUGUI _title;
        private readonly TextMeshProUGUI _subtitle;
        private readonly TextMeshProUGUI _aside;
        private readonly TextMeshProUGUI _empty;
        private readonly AvatarView _profile;
        private readonly List<EntryView> _entries = new();
        private readonly List<ButtonView> _buttons = new();
        private readonly RectTransform _back;
        private readonly TextMeshProUGUI _backLabel;
        private readonly TextMeshProUGUI _backKey;
        private readonly Image _backFill;
        private readonly Image _scrollTrack;
        private readonly Image _scrollThumb;
        private readonly TextMeshProUGUI _style;

        private TMP_SpriteAsset? _atlas;
        private Popup? _shownPopup;
        private (int Selected, int First, string BackKey, int Editing, string? Field) _shownState;
        private int _first;
        private int _entryCount;
        private int _rowCount;
        private int _buttonCount;

        public PopupView(Transform root, TextMeshProUGUI style, Image dim)
        {
            _style = style;
            _dim = dim;
            _box = CreatePanel(root, "Popup");
            _title = Ui.CreateLabel(_box, style, TextAlignmentOptions.BottomLeft, TitleSize);
            _title.color = Ui.Orange;
            _subtitle = Ui.CreateLabel(_box, style, TextAlignmentOptions.TopLeft, SubtitleSize);
            _subtitle.color = Inactive;
            _aside = Ui.CreateLabel(_box, style, TextAlignmentOptions.TopRight, SubtitleSize);
            _aside.color = Inactive;
            _aside.overflowMode = TextOverflowModes.Overflow;
            _empty = Ui.CreateLabel(_box, style, TextAlignmentOptions.MidlineLeft, ButtonSize);
            _empty.color = Inactive;
            _profile = new AvatarView(_box, AvatarSize);

            for (var index = 0; index < MaxRows; index++)
            {
                _entries.Add(new EntryView(_box, style));
            }

            _scrollTrack = Ui.CreateImage(_box, "Scroll", null);
            _scrollTrack.color = Ui.ScrollTrack;
            _scrollThumb = Ui.CreateImage(_box, "Thumb", null);
            _scrollThumb.color = Ui.Orange;
            _back = CreatePanel(root, "Back");
            _backFill = Ui.CreateImage(_back, "Selected", null);
            _backFill.color = SelectedFill;
            Ui.Stretch(_backFill.rectTransform);
            _backLabel = Ui.CreateLabel(_back, style, TextAlignmentOptions.MidlineLeft, ButtonSize);
            _backKey = Ui.CreateLabel(_back, style, TextAlignmentOptions.MidlineRight, ButtonSize);
            _backKey.overflowMode = TextOverflowModes.Overflow;
        }

        public void UseSprites(TMP_SpriteAsset atlas)
        {
            _atlas = atlas;
            _backKey.spriteAsset = atlas;
            _subtitle.spriteAsset = atlas;
            _aside.spriteAsset = atlas;

            foreach (ButtonView button in _buttons)
            {
                button.UseSprites(atlas);
            }
        }

        public int ArrowAt(int button, Vector2 mouse) => button < _buttons.Count ? _buttons[button].ArrowAt(mouse) : 0;

        public int Find(Vector2 mouse)
        {
            if (Ui.IsOver(_back, mouse)) return _entryCount + _buttonCount;

            for (var index = 0; index < _rowCount; index++)
            {
                if (_entries[index].IsOver(mouse)) return _first + index;
            }

            for (var index = 0; index < _buttonCount; index++)
            {
                if (_buttons[index].IsOver(mouse)) return _entryCount + index;
            }

            return NoItem;
        }

        public void SetActive(bool isActive)
        {
            Ui.SetActive(_dim, isActive);
            Ui.SetActive(_box, isActive);
            if (isActive) return;

            Ui.SetActive(_back, false);
        }

        public void Show(Popup popup, int selected, int first, string backKey, int editing, string? field)
        {
            (int, int, string, int, string?) state = (selected, first, backKey, editing, field);
            bool isSamePopup = ReferenceEquals(popup, _shownPopup) ||
                (_shownPopup is not null && _shownPopup.Matches(popup));
            bool isShown = isSamePopup && state == _shownState;

            if (!isShown)
            {
                _shownPopup = popup;
                _shownState = state;
                Layout(popup, selected, first, backKey, editing, field);
            }

            _profile.Refresh();

            for (var index = 0; index < _rowCount; index++)
            {
                _entries[index].RefreshAvatar();
            }

            Vector2 mouse = Input.mousePosition;

            for (var index = 0; index < _buttonCount; index++)
            {
                _buttons[index].ShowHover(mouse);
            }
        }

        private void Layout(Popup popup, int selected, int first, string backKey, int editing, string? field)
        {
            bool hasProfile = popup.Profile is not null;
            float width = hasProfile ? ProfileWidth : Width;
            float inner = width - 2f * Padding;
            float top = Padding;

            Ui.SetActive(_profile.Rect, hasProfile);

            _title.text = popup.Title.ToUpperInvariant();
            _subtitle.text = UpperOutsideTags(popup.Subtitle);
            _aside.text = UpperOutsideTags(popup.Aside);

            if (popup.Profile is { } profile)
            {
                _profile.Show(profile);
                Ui.PinTop(_profile.Rect, 0f, Padding, -top, AvatarSize, AvatarSize);

                float nameX = Padding + AvatarSize + 22f;
                float nameWidth = width - nameX - Padding;

                Ui.PinTop(_title.rectTransform, 0f, nameX, -top, nameWidth, AvatarSize * 0.62f);
                Ui.PinTop(_subtitle.rectTransform, 0f, nameX, -(top + AvatarSize * 0.62f), nameWidth, 40f);

                top += ProfileHeight;
            }
            else
            {
                Ui.PinTop(_title.rectTransform, 0f, Padding, -top, inner, 56f);
                Ui.PinTop(_subtitle.rectTransform, 0f, Padding, -(top + 56f), inner, 34f);
                Ui.PinTop(_aside.rectTransform, 0f, Padding, -(top + 56f), inner, 34f);

                bool hasSubtitle = popup.Subtitle.Length > 0 || popup.Aside.Length > 0;
                top += hasSubtitle ? HeadHeight : HeadHeight - 30f;
            }

            PopupEntry[] entries = popup.Entries ?? Array.Empty<PopupEntry>();
            int rows = Math.Min(entries.Length, MaxRows);
            first = Math.Clamp(first, 0, Math.Max(0, entries.Length - MaxRows));
            _first = first;
            _entryCount = entries.Length;
            _rowCount = rows;
            _buttonCount = popup.Buttons.Length;
            var separation = 0f;

            for (var index = 0; index < _entries.Count; index++)
            {
                int item = first + index;
                bool isUsed = index < rows;
                _entries[index].SetActive(isUsed);
                if (!isUsed) continue;

                float rowTop = top + index * (RowHeight + RowGap) + separation;

                _entries[index].Show(entries[item], Padding, rowTop, inner, item == selected);
                if (entries[item].IsSeparated && index < rows - 1) separation += BackGap;
            }

            bool hasScroll = entries.Length > MaxRows;

            Ui.SetActive(_scrollTrack, hasScroll);
            Ui.SetActive(_scrollThumb, hasScroll);

            if (hasScroll)
            {
                float listHeight = MaxRows * (RowHeight + RowGap) - RowGap + separation;
                float thumbHeight = listHeight * MaxRows / entries.Length;
                float thumbTop = (listHeight - thumbHeight) * first / (entries.Length - MaxRows);
                float scrollX = width - Padding / 2f - ScrollWidth / 2f;

                Ui.PinTop(_scrollTrack.rectTransform, 0f, scrollX, -top, ScrollWidth, listHeight);
                Ui.PinTop(_scrollThumb.rectTransform, 0f, scrollX, -(top + thumbTop), ScrollWidth, thumbHeight);
            }

            bool isList = popup.Entries is not null;
            _empty.text = isList && entries.Length == 0 ? popup.Empty.ToUpperInvariant() : string.Empty;
            Ui.PinTop(_empty.rectTransform, 0f, Padding, -top, inner, RowHeight);
            if (isList) top += Math.Max(rows, 1) * (RowHeight + RowGap) + 10f + separation;

            while (_buttons.Count < popup.Buttons.Length)
            {
                var button = new ButtonView(_box, _style);
                if (_atlas != null) button.UseSprites(_atlas);
                _buttons.Add(button);
            }

            for (var index = 0; index < _buttons.Count; index++)
            {
                bool isUsed = index < popup.Buttons.Length;
                _buttons[index].SetActive(isUsed);
                if (!isUsed) continue;

                bool isSelected = entries.Length + index == selected;
                string? typed = index == editing ? field : null;

                _buttons[index].Show(popup.Buttons[index], top, inner, isSelected, typed, backKey);

                top += ButtonHeight + ButtonGap;
            }

            float height = top - (popup.Buttons.Length > 0 ? ButtonGap : 0f) + Padding;
            var size = new Vector2(width, height);
            if (_box.sizeDelta != size) _box.sizeDelta = size;

            Ui.SetActive(_back, isList);
            if (!isList) return;

            _back.sizeDelta = new Vector2(width, BackHeight);
            _back.anchoredPosition = new Vector2(0f, -(height + BackHeight) / 2f - BackGap);
            bool isBackSelected = selected == entries.Length + popup.Buttons.Length;
            _backFill.enabled = isBackSelected;
            _backLabel.text = "BACK";
            Ui.Pin(_backLabel.rectTransform, 0f, Padding, width / 2f, BackHeight);

            _backKey.text = backKey;
            Ui.Pin(_backKey.rectTransform, 1f, -Padding, width / 2f, BackHeight);
        }
    }

    private sealed class EntryView
    {
        private readonly RectTransform _rect;
        private readonly Image _bar;
        private readonly AvatarView _avatar;
        private readonly RawImage _crown;
        private readonly TextMeshProUGUI _name;
        private readonly TextMeshProUGUI _status;

        public EntryView(Transform box, TextMeshProUGUI style)
        {
            _rect = Ui.CreateBox(box, "Entry");
            _bar = Ui.CreateImage(_rect, "Bar", null);
            _bar.color = SelectedFill;
            Ui.Stretch(_bar.rectTransform);

            _avatar = new AvatarView(_rect, RowAvatar);
            Ui.Pin(_avatar.Rect, 0f, 8f, RowAvatar, RowAvatar);
            _name = Ui.CreateLabel(_rect, style, TextAlignmentOptions.MidlineLeft, ButtonSize);
            _crown = Ui.CreateIcon(_rect, "Crown", CrownSize);
            _crown.texture = Icons.Get(Icon.Crown);
            _crown.color = Ui.Orange;
            _status = Ui.CreateLabel(_rect, style, TextAlignmentOptions.MidlineRight, ButtonSize * 0.8f);
            Ui.Pin(_status.rectTransform, 1f, -10f, StatusWidth, RowHeight);
        }

        public void RefreshAvatar() => _avatar.Refresh();

        public void SetActive(bool isActive) => Ui.SetActive(_rect, isActive);

        public bool IsOver(Vector2 mouse) => Ui.IsOver(_rect, mouse);

        public void Show(PopupEntry entry, float x, float top, float width, bool isSelected)
        {
            Ui.PinTop(_rect, 0f, x, -top, width, RowHeight);

            _bar.enabled = isSelected && !entry.IsHeader;

            Ui.SetActive(_avatar.Rect, entry.AvatarId is not null);
            Ui.SetActive(_status, !entry.IsHeader);

            if (entry.IsHeader)
            {
                _crown.enabled = false;
                _name.text = entry.Name.ToUpperInvariant();
                _name.color = entry.Tint ?? Inactive;
                Ui.Pin(_name.rectTransform, 0f, 8f, width - 16f, RowHeight);
                return;
            }

            if (entry.AvatarId is { } id) _avatar.Show(id);

            float nameX = entry.AvatarId is null ? 8f : 8f + RowAvatar + 12f;
            float room = width - nameX - StatusWidth - 20f - (entry.IsHost ? CrownSize + 8f : 0f);
            _name.text = entry.Name.ToUpperInvariant();
            _name.color = isSelected ? Color.white : Ui.Orange;
            Ui.Pin(_name.rectTransform, 0f, nameX, room, RowHeight);

            float nameWidth = Math.Min(_name.GetPreferredValues(_name.text).x, room);

            Ui.Pin(_crown.rectTransform, 0f, nameX + nameWidth + 8f, CrownSize, CrownSize);
            _crown.enabled = entry.IsHost && _crown.texture != null;
            _status.text = entry.Status.ToUpperInvariant();
            _status.color = entry.Tint ?? (isSelected ? Color.white : Inactive);
        }
    }

    private sealed class ButtonView
    {
        private readonly RectTransform _rect;
        private readonly Image _fill;
        private readonly TextMeshProUGUI _label;
        private readonly TextMeshProUGUI _key;
        private readonly TextMeshProUGUI _value;
        private readonly RawImage _left;
        private readonly RawImage _right;
        private readonly RawImage _lock;

        public ButtonView(Transform box, TextMeshProUGUI style)
        {
            _rect = Ui.CreateBox(box, "Button");
            _fill = Ui.CreateImage(_rect, "Fill", null);
            _fill.color = SelectedFill;
            Ui.Stretch(_fill.rectTransform);
            AddBorder(_rect, 1.5f);

            _label = Ui.CreateLabel(_rect, style, TextAlignmentOptions.MidlineLeft, ButtonSize);
            _key = Ui.CreateLabel(_rect, style, TextAlignmentOptions.MidlineRight, ButtonSize);
            _key.overflowMode = TextOverflowModes.Overflow;
            _value = Ui.CreateLabel(_rect, style, TextAlignmentOptions.Midline, ButtonSize);
            _value.overflowMode = TextOverflowModes.Overflow;
            _left = CreateArrow("Left");
            _left.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            _right = CreateArrow("Right");
            _lock = Ui.CreateIcon(_rect, "Lock", 24f);
            _lock.texture = Icons.Get(Icon.Lock);
            _lock.color = Inactive;
        }

        public int ArrowAt(Vector2 mouse)
        {
            if (!_left.enabled) return 0;

            if (Ui.IsOver(_left.rectTransform, mouse)) return -1;

            return Ui.IsOver(_right.rectTransform, mouse) ? 1 : 0;
        }

        public void UseSprites(TMP_SpriteAsset atlas) => _key.spriteAsset = atlas;

        public void SetActive(bool isActive) => Ui.SetActive(_rect, isActive);

        public bool IsOver(Vector2 mouse) => Ui.IsOver(_rect, mouse);

        public void Show(PopupButton button, float top, float width, bool isSelected, string? typed, string backKey)
        {
            bool isLocked = button.IsLocked;
            bool isEditing = typed is not null;
            string key = button.IsClose ? backKey : string.Empty;
            string value = typed ?? button.Value.ToUpperInvariant();

            Ui.PinTop(_rect, 0f, Padding, -top, width, ButtonHeight);

            _fill.enabled = isSelected;
            _label.text = button.Label.ToUpperInvariant();
            Color labelColor = button.IsHighlighted ? Ui.Green : Color.white;
            _label.color = isLocked ? Inactive : labelColor;
            bool hasRight = key.Length > 0 || value.Length > 0;
            float keyWidth = hasRight ? KeyWidth : 40f;

            Ui.Pin(_label.rectTransform, 0f, 18f, width - keyWidth, ButtonHeight);

            _key.text = key;
            Ui.Pin(_key.rectTransform, 1f, -14f, KeyWidth, ButtonHeight);

            _lock.enabled = isLocked && _lock.texture != null;
            Ui.Pin(_lock.rectTransform, 1f, -RightInset, 24f, 24f);

            _value.text = value;
            Color valueColor = isLocked ? Inactive : Ui.Orange;
            _value.color = isEditing ? Color.white : valueColor;
            float valueRight = isLocked ? RightInset + 24f + ArrowGap : RightInset + ArrowSize + ArrowGap;

            Ui.Pin(_value.rectTransform, 1f, -valueRight, ValueWidth, ButtonHeight);

            _left.enabled = button.Step is not null && !isLocked && _left.texture != null;
            _right.enabled = _left.enabled;
            Ui.Pin(_right.rectTransform, 1f, -RightInset, ArrowSize, ArrowSize);
            Ui.Pin(_left.rectTransform, 1f, -(valueRight + ValueWidth + ArrowGap) - ArrowSize, ArrowSize,
                ArrowSize);
        }

        public void ShowHover(Vector2 mouse)
        {
            if (!_left.enabled) return;

            _left.color = Ui.IsOver(_left.rectTransform, mouse) ? Color.white : Ui.Orange;
            _right.color = Ui.IsOver(_right.rectTransform, mouse) ? Color.white : Ui.Orange;
        }

        private RawImage CreateArrow(string name)
        {
            RawImage arrow = Ui.CreateIcon(_rect, name, ArrowSize);
            arrow.texture = Icons.Get(Icon.Arrow);
            return arrow;
        }
    }
}
