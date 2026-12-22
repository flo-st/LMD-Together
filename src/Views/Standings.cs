using Il2CppTMPro;
using Steamworks;
using UnityEngine;
using UnityEngine.UI;

namespace LmdTogether.Views;

internal enum RaceMark
{
    None,
    Gold,
    Silver,
    Bronze,
    Flag,
}

internal enum StandingsButton
{
    None,
    Spectate,
    Lobby,
}

internal readonly record struct RaceRow(
    SteamId RiderId,
    string Place,
    string Name,
    string Time,
    int Crashes,
    string Cell,
    RaceMark Mark,
    bool IsHost,
    bool IsCrashed,
    bool IsLocal);

internal sealed class Standings
{
    private const float RowHeight = 35f;
    private const float RowGap = 2f;
    private const float RowWidth = 285f;
    private const float TextScale = 0.95f;
    private const float PlaceInset = 2f;
    private const float PlaceWidth = 30f;
    private const float AvatarX = PlaceInset + PlaceWidth + 2f;
    private const float AvatarSize = 29f;
    private const float NameX = AvatarX + AvatarSize + 8f;
    private const float CrownGap = 6f;
    private const float CrownSize = 18f;
    private const float EndPadding = 7f;
    private const float DividerWidth = 2f;
    private const float CellWidth = 52f;
    private const float NameArea = RowWidth - NameX - EndPadding - DividerWidth - CellWidth;
    private const float MarkSize = 22f;
    private const float TimeGap = 12f;
    private const float CrashWidth = 50f;
    private const float CrashIconSize = 18f;
    private const float CrashGap = 6f;
    private const float CrashIconGap = 4f;
    private const string WidestTime = "00:00.000";
    private const float ButtonGap = 12f;
    private const float ButtonInset = 14f;

    private static readonly float[] StairWidths = { 96f, 68f, 40f };
    private static readonly Color Silver = new(0.788f, 0.82f, 0.851f);
    private static readonly Color Bronze = new(0.784f, 0.541f, 0.353f);

    private readonly RectTransform _rect;
    private readonly TextMeshProUGUI _style;
    private readonly List<RowView> _rows = new();
    private readonly float _timeWidth;
    private readonly RectTransform _buttonBar;
    private readonly TextButton _spectateButton;
    private readonly TextButton _lobbyButton;

    private int _shownRows;
    private float _shownWidth;

    public Standings(Transform root, TextMeshProUGUI style)
    {
        _style = style;
        _rect = Ui.CreateBox(root, "Standings");
        Ui.Anchor(_rect, Vector2.one, Vector2.one);
        _timeWidth = style.GetPreferredValues(WidestTime).x * TextScale;

        _buttonBar = Ui.CreateBox(_rect, "Buttons");
        Ui.Anchor(_buttonBar, Vector2.one, Vector2.one);
        Ui.AddBar(_buttonBar);
        float size = style.fontSize * TextScale;
        _spectateButton = new TextButton(_buttonBar, style, "Spectate", TextAlignmentOptions.MidlineLeft, size);
        _lobbyButton = new TextButton(_buttonBar, style, "Lobby", TextAlignmentOptions.MidlineRight, size);

        _rect.gameObject.SetActive(false);
    }

    public void UseSprites(TMP_SpriteAsset atlas)
    {
        _spectateButton.UseSprites(atlas);
        _lobbyButton.UseSprites(atlas);
    }

    public StandingsButton ShowButtons(string spectateText, string lobbyText, Vector2 mouse)
    {
        bool isShown = spectateText.Length > 0 || lobbyText.Length > 0;
        Ui.SetActive(_buttonBar, isShown);
        if (!isShown) return StandingsButton.None;

        var size = new Vector2(_shownWidth, RowHeight);
        if (_buttonBar.sizeDelta != size) _buttonBar.sizeDelta = size;

        var position = new Vector2(0f, -_shownRows * (RowHeight + RowGap) - ButtonGap);
        if (_buttonBar.anchoredPosition != position) _buttonBar.anchoredPosition = position;

        _spectateButton.Show(spectateText);
        _spectateButton.Place(0f, ButtonInset, RowHeight);
        _lobbyButton.Show(lobbyText);
        _lobbyButton.Place(1f, -ButtonInset, RowHeight);

        bool isOverLobby = _lobbyButton.Hover(mouse);
        bool isOverSpectate = _spectateButton.Hover(mouse);
        if (isOverLobby) return StandingsButton.Lobby;

        return isOverSpectate ? StandingsButton.Spectate : StandingsButton.None;
    }

    public void Show(IReadOnlyList<RaceRow> rows, bool isResult, bool isShown)
    {
        Ui.SetActive(_rect, isShown);
        if (!isShown) return;

        while (_rows.Count < rows.Count)
        {
            _rows.Add(new RowView(_rect, _style, _timeWidth, _rows.Count));
        }

        float width = isResult ? RowWidth + _timeWidth + TimeGap + CrashWidth : RowWidth;
        float shift = HasCells(rows) ? 0f : CellWidth + DividerWidth;

        for (var index = 0; index < _rows.Count; index++)
        {
            bool isUsed = index < rows.Count;
            _rows[index].SetActive(isUsed);
            if (isUsed) _rows[index].Show(rows[index], width + Stair(rows, index), shift, isResult);
        }

        _shownRows = rows.Count;
        _shownWidth = width + Stair(rows, rows.Count - 1);
        var size = new Vector2(width + StairWidths[0], rows.Count * (RowHeight + RowGap));
        if (_rect.sizeDelta != size) _rect.sizeDelta = size;
    }

    public void Place(Vector2 anchor, float pivotX, Vector2 position)
    {
        if (_rect.anchorMin != anchor)
        {
            _rect.anchorMin = anchor;
            _rect.anchorMax = anchor;
        }

        if (_rect.pivot.x != pivotX) _rect.pivot = new Vector2(pivotX, 1f);

        _rect.anchoredPosition = position;
    }

    private static bool HasCells(IReadOnlyList<RaceRow> rows)
    {
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].Cell.Length > 0 || rows[index].Mark != RaceMark.None) return true;
        }

        return false;
    }

    private static float Stair(IReadOnlyList<RaceRow> rows, int index)
    {
        if (index < 0 || !int.TryParse(rows[index].Place, out int place)) return 0f;

        return place <= StairWidths.Length ? StairWidths[place - 1] : 0f;
    }

    private static (Icon Icon, Color Color) MarkIcon(RaceMark mark) => mark switch
    {
        RaceMark.Gold => (Icon.Trophy, Ui.Orange),
        RaceMark.Silver => (Icon.Medal, Silver),
        RaceMark.Bronze => (Icon.Medal, Bronze),
        _ => (Icon.Flag, Color.white),
    };

    private sealed class RowView
    {
        private readonly RectTransform _rect;
        private readonly Shade _tint;
        private readonly TextMeshProUGUI _place;
        private readonly TextMeshProUGUI _name;
        private readonly TextMeshProUGUI _time;
        private readonly TextMeshProUGUI _count;
        private readonly TextMeshProUGUI _crashes;
        private readonly RawImage _crashIcon;
        private readonly AvatarView _avatar;
        private readonly RawImage _crown;
        private readonly RawImage _mark;

        private RaceRow? _shown;

        public RowView(Transform parent, TextMeshProUGUI style, float timeWidth, int index)
        {
            _rect = Ui.CreateBox(parent, "Row");
            Ui.Anchor(_rect, Vector2.one, Vector2.one);
            _rect.anchoredPosition = new Vector2(0f, -index * (RowHeight + RowGap));

            Ui.AddBar(_rect);
            _tint = new Shade(_rect, "Tint");

            _place = Text(style, TextAlignmentOptions.Midline);
            Ui.Pin(_place.rectTransform, 0f, PlaceInset, PlaceWidth, RowHeight);

            _avatar = new AvatarView(_rect, AvatarSize);
            Ui.Pin(_avatar.Rect, 0f, AvatarX, AvatarSize, AvatarSize);

            _name = Text(style, TextAlignmentOptions.MidlineLeft);
            _name.overflowMode = TextOverflowModes.Ellipsis;
            Ui.Pin(_name.rectTransform, 0f, NameX, NameArea, RowHeight);

            _crown = Ui.CreateIcon(_rect, "Crown", CrownSize);
            _crown.texture = Icons.Get(Icon.Crown);
            _crown.color = Ui.Orange;

            float crashRight = -(CellWidth + DividerWidth + CrashGap);
            _time = Text(style, TextAlignmentOptions.MidlineRight);
            Ui.Pin(_time.rectTransform, 1f, crashRight - CrashWidth - TimeGap, timeWidth, RowHeight);

            _crashIcon = Ui.CreateIcon(_rect, "Crashes", CrashIconSize);
            _crashIcon.texture = Icons.Get(Icon.Bandage);
            Ui.Pin(_crashIcon.rectTransform, 1f, crashRight - CrashWidth + CrashIconSize, CrashIconSize, CrashIconSize);

            _crashes = Text(style, TextAlignmentOptions.MidlineLeft);
            Ui.Pin(_crashes.rectTransform, 1f, crashRight, CrashWidth - CrashIconSize - CrashIconGap, RowHeight);

            _count = Text(style, TextAlignmentOptions.Midline);
            Ui.Pin(_count.rectTransform, 1f, 0f, CellWidth, RowHeight);

            _mark = Ui.CreateIcon(_rect, "Mark", MarkSize);
            Ui.Pin(_mark.rectTransform, 1f, -(CellWidth - MarkSize) / 2f, MarkSize, MarkSize);
        }

        public void SetActive(bool isActive) => Ui.SetActive(_rect, isActive);

        public void Show(RaceRow row, float width, float shift, bool isResult)
        {
            if (_rect.sizeDelta.x != width) _rect.sizeDelta = new Vector2(width, RowHeight);

            var position = new Vector2(shift, _rect.anchoredPosition.y);
            if (_rect.anchoredPosition != position) _rect.anchoredPosition = position;

            Ui.SetActive(_time, isResult);
            Ui.SetActive(_crashes, isResult);
            Ui.SetActive(_crashIcon, isResult && _crashIcon.texture != null);
            _avatar.Show(row.RiderId);
            if (_shown == row) return;

            _shown = row;
            _place.text = row.Place;
            _name.text = row.Name;
            _time.text = row.Time;

            float nameRoom = row.IsHost ? NameArea - CrownGap - CrownSize : NameArea;
            _name.rectTransform.sizeDelta = new Vector2(nameRoom, RowHeight);
            float nameWidth = Math.Min(_name.GetPreferredValues(row.Name).x, nameRoom);

            Ui.Pin(_crown.rectTransform, 0f, NameX + nameWidth + CrownGap, CrownSize, CrownSize);
            _crown.enabled = row.IsHost && _crown.texture != null;

            _tint.Show(row.IsCrashed, Ui.CrashedTint);

            Color textColor = Ui.NameColor(row.IsLocal);
            _place.color = textColor;
            _name.color = textColor;
            _count.color = textColor;

            bool hasMark = row.Mark != RaceMark.None;
            (Icon icon, Color color) = MarkIcon(row.Mark);
            _mark.texture = hasMark ? Icons.Get(icon) : null;
            _mark.color = color;
            _mark.enabled = hasMark && _mark.texture != null;
            _count.text = hasMark ? string.Empty : row.Cell;
            _crashes.text = row.Crashes.ToString();
        }

        private TextMeshProUGUI Text(TextMeshProUGUI style, TextAlignmentOptions alignment)
        {
            TextMeshProUGUI text = Ui.CreateText(_rect, style, alignment);
            text.fontSize = style.fontSize * TextScale;
            return text;
        }
    }
}
