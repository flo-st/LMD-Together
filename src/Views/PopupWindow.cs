using System.Text;
using Il2CppRewired.Integration.UnityUI;
using Il2CppTMPro;
using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Multiplayer;
using LmdTogether.Steam;
using Steamworks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LmdTogether.Views;

internal readonly record struct PopupButton(
    string Label,
    Action? Run = null,
    Func<Popup>? Open = null,
    bool IsLocked = false,
    string Value = "",
    Action<int>? Step = null,
    Action<string>? Submit = null,
    bool IsMasked = false,
    bool IsHighlighted = false)
{
    public bool IsClose => Run is null && Open is null && Submit is null && Step is null;

    public bool Matches(PopupButton other) =>
        WithoutActions() == other.WithoutActions() &&
        IsClose == other.IsClose &&
        Step is null == other.Step is null;

    private PopupButton WithoutActions() => this with { Run = null, Open = null, Step = null, Submit = null };
}

internal readonly record struct PopupEntry(
    SteamId? AvatarId,
    string Name,
    string Status,
    bool IsHost,
    Func<Popup>? Open,
    bool IsHeader = false,
    Color? Tint = null,
    bool IsSeparated = false)
{
    public static PopupEntry Header(string name, Color tint) =>
        new(default, name, string.Empty, false, null, IsHeader: true, Tint: tint);

    public bool Matches(PopupEntry other) => this with { Open = null } == other with { Open = null };
}

internal sealed record Popup(
    string Title,
    string Subtitle,
    PopupButton[] Buttons,
    PopupEntry[]? Entries = null,
    SteamId? Profile = null,
    string Empty = "",
    string Aside = "")
{
    public bool Matches(Popup other)
    {
        bool isSameText = Title == other.Title && Subtitle == other.Subtitle && Profile == other.Profile &&
                          Empty == other.Empty && Aside == other.Aside;
        bool isSameShape = Buttons.Length == other.Buttons.Length && Entries is null == other.Entries is null;
        if (!isSameText || !isSameShape) return false;

        for (var index = 0; index < Buttons.Length; index++)
        {
            if (!Buttons[index].Matches(other.Buttons[index])) return false;
        }

        PopupEntry[] entries = Entries ?? Array.Empty<PopupEntry>();
        PopupEntry[] otherEntries = other.Entries ?? Array.Empty<PopupEntry>();
        if (entries.Length != otherEntries.Length) return false;

        for (var index = 0; index < entries.Length; index++)
        {
            if (!entries[index].Matches(otherEntries[index])) return false;
        }

        return true;
    }
}

internal sealed partial class PopupWindow
{
    private const float Width = 600f;
    private const float ProfileWidth = 680f;
    private const float Padding = 26f;
    private const float TitleSize = 46f;
    private const float SubtitleSize = 24f;
    private const float HeadHeight = 104f;
    private const float ProfileHeight = 150f;
    private const float AvatarSize = 108f;
    private const float ButtonHeight = 48f;
    private const float ButtonGap = 12f;
    private const float ButtonSize = 30f;
    private const float RowHeight = 46f;
    private const float RowGap = 4f;
    private const float RowAvatar = 34f;
    private const float CrownSize = 22f;
    private const float StatusWidth = 220f;
    private const float BackGap = 12f;
    private const float BackHeight = 54f;
    private const float BorderWidth = 4f;
    private const string GameStyleName = "GameStyle";
    private const string FillName = "Fill";
    private const string BorderName = "Border";
    private const int MaxRows = 8;
    private const int MaxLevels = 3;
    private const float StickThreshold = 0.5f;
    private const float FallbackRepeatDelay = 0.5f;
    private const float FallbackRepeatInterval = 0.1f;
    private const int NoItem = -1;
    private const float ScrollWidth = 4f;
    private const float KeyWidth = 260f;
    private const float ArrowSize = 22f;
    private const float ValueWidth = 190f;
    private const float ArrowGap = 10f;
    private const float RightInset = 16f;
    private const float RefreshSeconds = 0.25f;

    private static readonly Color Dim = new(0f, 0f, 0f, 0.6f);
    private static readonly Color Fill = new(0f, 0.149f, 0.149f, 1f);
    private static readonly Color SelectedFill = new(0.914f, 0.675f, 0.314f, 0.32f);
    private static readonly Color Inactive = new(1f, 1f, 1f, 0.6f);
    private static readonly List<RectTransform> Panels = new();

    private readonly List<PopupView> _views = new();
    private readonly List<Page> _pages = new();

    private readonly ChatInput _field = new();

    private static (float Delay, float Interval)? _gameRepeat;
    private static Image[]? _gameStyle;

    private RectTransform? _root;
    private float _nextStepAt;
    private int _heldStep;
    private Vector3 _mouse;
    private int _editing = NoItem;
    private int _editingDepth;

    public bool IsOpen => _root != null && (_root.gameObject.activeSelf || InputPause.IsResuming);
    public bool IsShown => _root != null && _root.gameObject.activeSelf;
    public bool IsEditing => _editing != NoItem && IsShown;

    private static (float Delay, float Interval) Repeat => _gameRepeat ?? ReadGameRepeat();

    private PopupView TopView => _views[Math.Min(_pages.Count, MaxLevels) - 1];

    public void Build(Transform root, TextMeshProUGUI style)
    {
        _root = Ui.CreateBox(root, "Multiplayer window");
        Ui.Stretch(_root);

        for (var level = 0; level < MaxLevels; level++)
        {
            Image dim = Ui.CreateImage(_root, "Dim", null);
            dim.color = Dim;
            dim.raycastTarget = true;
            Ui.Stretch(dim.rectTransform);
            _views.Add(new PopupView(_root, style, dim));
        }

        _root.gameObject.SetActive(false);
    }

    public void UseSprites(TMP_SpriteAsset atlas)
    {
        foreach (PopupView view in _views)
        {
            view.UseSprites(atlas);
        }
    }

    public void Open(Func<Popup> root)
    {
        if (_root == null) return;

        _pages.Clear();
        _pages.Add(new Page(root));

        _editing = NoItem;

        _root.gameObject.SetActive(true);
        InputPause.Hold(nameof(PopupWindow));
        Ui.PlaySelectSound();
    }

    public void Close()
    {
        if (_root == null || !_root.gameObject.activeSelf) return;

        _editing = NoItem;

        _root.gameObject.SetActive(false);
        InputPause.Release(nameof(PopupWindow));
        Ui.PlaySelectSound();
    }

    public void Back(int levels)
    {
        for (var level = 0; level < levels && _pages.Count > 0; level++)
        {
            Pop();
        }
    }

    public void Update(string backKey)
    {
        if (!IsShown || _pages.Count == 0) return;

        Popup top = _pages[^1].Get();
        if (IsEditing) UpdateField(top);
        else HandleInput(top);

        if (!IsShown || _pages.Count == 0) return;

        int first = Math.Max(0, _pages.Count - MaxLevels);

        for (var level = 0; level < _views.Count; level++)
        {
            int index = first + level;
            bool isUsed = index < _pages.Count;
            _views[level].SetActive(isUsed);
            if (!isUsed) continue;

            Page page = _pages[index];
            Popup popup = page.Get();
            bool isTop = index == _pages.Count - 1;
            string? field = isTop && IsEditing ? FieldText(popup) : null;

            _views[level].Show(popup, page.Selected, page.First, backKey, isTop ? _editing : NoItem, field);
        }
    }

    public static void UseGameStyle(Image[] layers)
    {
        _gameStyle = layers;

        Panels.RemoveAll(panel => panel == null);

        foreach (RectTransform panel in Panels)
        {
            ApplyGameStyle(panel, layers);
        }
    }

    private string FieldText(Popup popup)
    {
        bool isMasked = _editing < popup.Buttons.Length && popup.Buttons[_editing].IsMasked;
        string text = isMasked ? new string('*', _field.Text.Length) : SteamUsers.Defuse(_field.Text);
        string caret = TextTyping.IsCaretOn(Time.unscaledTime) ? "<color=#FFFFFF>|</color>" : "<alpha=#00>|<alpha=#FF>";
        return $"{text[.._field.Cursor]}{caret}{text[_field.Cursor..]}";
    }

    private void UpdateField(Popup popup)
    {
        if (_editingDepth != _pages.Count || _editing >= popup.Buttons.Length)
        {
            _editing = NoItem;
            return;
        }

        PopupButton button = popup.Buttons[_editing];
        int entries = popup.Entries?.Length ?? 0;

        if (Input.GetMouseButtonDown(0) && TopView.Find(Input.mousePosition) != entries + _editing)
        {
            _editing = NoItem;
            HandleInput(popup);
            return;
        }

        switch (TextTyping.Read(_field, canCopy: !button.IsMasked))
        {
            case TypingResult.Cancel:
                _editing = NoItem;

                Ui.PlaySelectSound();
                break;
            case TypingResult.Submit:
                _editing = NoItem;

                Ui.PlaySelectSound();
                button.Submit?.Invoke(_field.Text);
                MarkStale();
                break;
        }
    }

    private static int CountOf(Popup popup) =>
        (popup.Entries?.Length ?? 0) + popup.Buttons.Length + (popup.Entries is not null ? 1 : 0);

    private void HandleInput(Popup popup)
    {
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace)
            || Input.GetKeyDown(KeyCode.JoystickButton1) || Input.GetMouseButtonDown(1))
        {
            Pop();
            return;
        }

        int count = CountOf(popup);
        int entries = popup.Entries?.Length ?? 0;
        int hovered = TopView.Find(Input.mousePosition);
        int selected = UpdateSelection(popup, count, entries, hovered);
        int side = ReadSide();

        if (side != 0 && TryStep(popup, selected - entries, side)) return;

        if (Input.GetMouseButtonDown(0))
        {
            int hoveredButton = hovered - entries;
            bool isOnButton = hoveredButton >= 0 && hoveredButton < popup.Buttons.Length;
            int arrow = isOnButton ? TopView.ArrowAt(hoveredButton, Input.mousePosition) : 0;

            if (arrow != 0 && TryStep(popup, hoveredButton, arrow)) return;

            if (IsPickable(popup, hovered, count)) Pick(popup, hovered);

            return;
        }

        bool isPicked = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)
            || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.JoystickButton0);
        if (isPicked && count > 0) Pick(popup, selected);
    }

    private int UpdateSelection(Popup popup, int count, int entries, int hovered)
    {
        Page page = _pages[^1];
        int selected = Math.Clamp(page.Selected, 0, Math.Max(0, count - 1));
        int maxFirst = Math.Max(0, entries - MaxRows);
        int first = Math.Clamp(page.First, 0, maxFirst);
        float wheel = Input.mouseScrollDelta.y;
        if (wheel != 0f) first = Math.Clamp(first - Math.Sign(wheel), 0, maxFirst);

        int step = ReadStep();
        if (step != 0 && count > 0) selected = NextSelectable(popup, selected, step);

        if (count > 0 && !IsSelectable(popup, selected)) selected = NextSelectable(popup, selected, 1);

        if (step != 0 && count > 0 && selected < entries)
        {
            first = Math.Clamp(Math.Clamp(first, selected - MaxRows + 1, selected), 0, maxFirst);
        }

        bool hasMouseMoved = Input.mousePosition != _mouse;
        _mouse = Input.mousePosition;
        if (hasMouseMoved && IsPickable(popup, hovered, count)) selected = hovered;

        page.First = first;
        page.Selected = selected;
        return selected;
    }

    private bool TryStep(Popup popup, int buttonIndex, int side)
    {
        bool isButton = buttonIndex >= 0 && buttonIndex < popup.Buttons.Length;
        if (!isButton || popup.Buttons[buttonIndex] is not { Step: { } step, IsLocked: false }) return false;

        Ui.PlaySelectSound();
        step(side);
        MarkStale();
        return true;
    }

    private static bool IsPickable(Popup popup, int index, int count) =>
        index >= 0 && index < count && IsSelectable(popup, index);

    private static bool IsSelectable(Popup popup, int index) =>
        popup.Entries is not { } entries || index >= entries.Length || !entries[index].IsHeader;

    private static int NextSelectable(Popup popup, int from, int step)
    {
        int count = CountOf(popup);
        int index = from;

        for (var tries = 0; tries < count; tries++)
        {
            index = (index + step + count) % count;
            if (IsSelectable(popup, index)) return index;
        }

        return from;
    }

    private static int ReadSide()
    {
        if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)) return -1;

        if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D)) return 1;

        return InputPause.ReadDpad(isSideways: true);
    }

    private void Pop()
    {
        _pages.RemoveAt(_pages.Count - 1);
        MarkStale();
        if (_pages.Count == 0) Close();
        else Ui.PlaySelectSound();
    }

    private void Push(Func<Popup> popup)
    {
        _pages.Add(new Page(popup));
    }

    private void Pick(Popup popup, int selected)
    {
        int entries = popup.Entries?.Length ?? 0;

        if (selected < entries)
        {
            if (popup.Entries![selected].Open is not { } open) return;

            Ui.PlaySelectSound();
            Push(open);
            return;
        }

        if (selected - entries >= popup.Buttons.Length)
        {
            Pop();
            return;
        }

        PopupButton button = popup.Buttons[selected - entries];
        if (button.IsLocked) return;

        if (button.IsClose)
        {
            Pop();
            return;
        }

        Ui.PlaySelectSound();

        if (button.Submit is not null)
        {
            _editing = selected - entries;
            _editingDepth = _pages.Count;

            _field.Clear();
            TextTyping.Start();
            return;
        }

        if (button.Open is { } next)
        {
            Push(next);
            return;
        }

        button.Run?.Invoke();
        MarkStale();
    }

    private void MarkStale()
    {
        foreach (Page page in _pages)
        {
            page.MarkStale();
        }
    }

    private int ReadStep()
    {
        int held = ReadHeldStep();
        float now = Time.unscaledTime;

        if (held != _heldStep)
        {
            _heldStep = held;
            _nextStepAt = now + Repeat.Delay;
            return held;
        }

        if (held == 0 || now < _nextStepAt) return 0;

        _nextStepAt = now + Repeat.Interval;
        return held;
    }

    private static (float Delay, float Interval) ReadGameRepeat()
    {
        EventSystem? events = EventSystem.current;
        RewiredStandaloneInputModule? module = events != null && events.currentInputModule != null
            ? events.currentInputModule.TryCast<RewiredStandaloneInputModule>()
            : null;
        if (module == null || module.inputActionsPerSecond <= 0f) return (FallbackRepeatDelay, FallbackRepeatInterval);

        _gameRepeat = (module.repeatDelay, 1f / module.inputActionsPerSecond);

        return _gameRepeat.Value;
    }

    private static int ReadHeldStep()
    {
        if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W)) return -1;

        if (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S)) return 1;

        int dpad = InputPause.ReadDpad(isHeld: true);
        if (dpad != 0) return dpad;

        float stick = ReadVertical();
        if (Math.Abs(stick) < StickThreshold) return 0;

        return stick > 0f ? -1 : 1;
    }

    private static float ReadVertical() => Safe.Read(() => Input.GetAxisRaw("Vertical"), 0f);

    private static void AddBorder(RectTransform rect, float width)
    {
        (Vector2 Min, Vector2 Max, Vector2 Size)[] edges =
        {
            (Vector2.zero, new Vector2(1f, 0f), new Vector2(0f, width)),
            (new Vector2(0f, 1f), Vector2.one, new Vector2(0f, width)),
            (Vector2.zero, new Vector2(0f, 1f), new Vector2(width, 0f)),
            (new Vector2(1f, 0f), Vector2.one, new Vector2(width, 0f)),
        };

        foreach ((Vector2 min, Vector2 max, Vector2 size) in edges)
        {
            Image edge = Ui.CreateImage(rect, BorderName, null);
            edge.color = Ui.Orange;
            RectTransform edgeRect = edge.rectTransform;
            edgeRect.anchorMin = min;
            edgeRect.anchorMax = max;
            edgeRect.pivot = new Vector2(0.5f, 0.5f);
            edgeRect.sizeDelta = size;
            edgeRect.anchoredPosition = Vector2.zero;
        }
    }

    private static string UpperOutsideTags(string text)
    {
        var upper = new StringBuilder(text.Length);
        var isInTag = false;

        foreach (char character in text)
        {
            if (character == '<') isInTag = true;
            upper.Append(isInTag ? character : char.ToUpperInvariant(character));
            if (character == '>') isInTag = false;
        }

        return upper.ToString();
    }

    private static RectTransform CreatePanel(Transform root, string name)
    {
        RectTransform rect = Ui.CreateBox(root, name);
        Ui.Anchor(rect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
        Image fill = Ui.CreateImage(rect, FillName, null);
        fill.color = Fill;
        Ui.Stretch(fill.rectTransform);
        AddBorder(rect, BorderWidth);
        Panels.Add(rect);
        if (_gameStyle != null) ApplyGameStyle(rect, _gameStyle);

        return rect;
    }

    private static void ApplyGameStyle(RectTransform panel, Image[] layers)
    {
        if (panel.Find(GameStyleName) != null) return;

        RectTransform style = Ui.CreateBox(panel, GameStyleName);
        Ui.Stretch(style);
        style.SetAsFirstSibling();

        foreach (Image layer in layers)
        {
            Image copy = Ui.CreateImage(style, layer.name, null);
            copy.sprite = layer.sprite;
            copy.type = layer.type;
            copy.color = layer.color;
            copy.fillCenter = layer.fillCenter;
            copy.pixelsPerUnitMultiplier = layer.pixelsPerUnitMultiplier;
            copy.preserveAspect = layer.preserveAspect;
            copy.material = layer.material;
            RectTransform source = layer.rectTransform;
            RectTransform target = copy.rectTransform;
            target.anchorMin = source.anchorMin;
            target.anchorMax = source.anchorMax;
            target.pivot = source.pivot;
            target.offsetMin = source.offsetMin;
            target.offsetMax = source.offsetMax;
            Shadow? shadow = layer.GetComponent<Shadow>();
            if (shadow == null) continue;

            Shadow copiedShadow = copy.gameObject.AddComponent<Shadow>();
            copiedShadow.effectColor = shadow.effectColor;
            copiedShadow.effectDistance = shadow.effectDistance;
            copiedShadow.useGraphicAlpha = shadow.useGraphicAlpha;
        }

        for (var index = 0; index < panel.childCount; index++)
        {
            Transform child = panel.GetChild(index);
            if (child.name is FillName or BorderName) child.gameObject.SetActive(false);
        }
    }
}
