using Il2CppTMPro;
using LmdTogether.Game;
using LmdTogether.Multiplayer;
using UnityEngine;
using UnityEngine.UI;

namespace LmdTogether.Views;

internal readonly record struct ChatTyping(string Text, int Cursor, int SelectionStart, int SelectionEnd);

internal readonly record struct ChatState(
    IReadOnlyList<ChatLine> Lines,
    int Shown,
    bool IsTyping,
    ChatTyping Typing,
    int Scroll,
    float Now,
    float ShowSeconds,
    bool IsInLevel,
    string Prompt);

internal sealed class ChatView
{
    public const int MaxRows = 10;

    private const float Width = 560f;
    private const float RowHeight = 30f;
    private const float TextScale = 0.72f;
    private const float Inset = 10f;
    private const float Padding = 8f;
    private const float InputHeight = 36f;
    private const float PromptHeight = 30f;
    private const float InputGap = 6f;
    private const float ListBottom = PromptHeight + InputHeight + InputGap;
    private const float Left = 24f;
    private const float MenuBottom = 130f;
    private const float LevelBottom = 24f;
    private const float BackdropAlpha = 0.6f;
    private const float FadeSeconds = 2f;
    private const float CaretWidth = 2f;
    private const float CaretHeight = 22f;
    private const float MarkMargin = 4f;

    private static readonly Color InputFill = new(0.07f, 0.07f, 0.09f, 0.95f);
    private static readonly Color SelectionFill = new(Ui.Orange.r, Ui.Orange.g, Ui.Orange.b, 0.4f);

    private readonly RectTransform _root;
    private readonly Image _backdrop;
    private readonly List<Row> _rows = new();
    private readonly RectTransform _input;
    private readonly TextMeshProUGUI _inputText;
    private readonly Image _selection;
    private readonly Image _caret;
    private readonly TextMeshProUGUI _prompt;
    private readonly Image _scrollTrack;
    private readonly Image _scrollThumb;

    private float _shift;
    private ChatTyping? _shownTyping;
    private float _caretX;
    private float _typedWidth;
    private float _markBottom = (InputHeight - CaretHeight) / 2f;
    private float _markHeight = CaretHeight;
    private bool _isMeasured;
    private string? _shownPrompt;

    public ChatView(Transform root, TextMeshProUGUI style)
    {
        _root = Ui.CreateBox(root, "Chat");
        Ui.Anchor(_root, Vector2.zero, Vector2.zero);
        _root.sizeDelta = new Vector2(Width, MaxRows * RowHeight + ListBottom);
        _backdrop = Ui.CreateImage(_root, "Backdrop", null);

        for (var index = 0; index < MaxRows; index++)
        {
            _rows.Add(new Row(_root, style));
        }

        _input = Ui.CreateBox(_root, "Input");
        Image fill = Ui.CreateImage(_input, "Fill", null);
        fill.color = InputFill;
        Ui.Stretch(fill.rectTransform);
        Image border = Ui.CreateImage(_input, "Border", null);
        border.color = Ui.Orange;
        RectTransform borderRect = border.rectTransform;
        borderRect.anchorMin = Vector2.zero;
        borderRect.anchorMax = new Vector2(1f, 0f);
        borderRect.pivot = new Vector2(0.5f, 0f);
        borderRect.sizeDelta = new Vector2(0f, 2f);

        _input.gameObject.AddComponent<RectMask2D>();

        _selection = Ui.CreateImage(_input, "Selection", null);
        _selection.color = SelectionFill;
        _inputText = Text(_input, style);
        _inputText.overflowMode = TextOverflowModes.Overflow;
        _inputText.alignment = TextAlignmentOptions.Left;
        _inputText.richText = false;
        _caret = Ui.CreateImage(_input, "Caret", null);
        _caret.color = Color.white;
        _prompt = Text(_root, style);
        _prompt.overflowMode = TextOverflowModes.Overflow;

        _scrollTrack = Ui.CreateImage(_root, "Scroll", null);
        _scrollTrack.color = Ui.ScrollTrack;
        _scrollThumb = Ui.CreateImage(_root, "Thumb", null);
        _scrollThumb.color = Ui.Orange;

        _root.gameObject.SetActive(false);
    }

    public void UseSprites(TMP_SpriteAsset atlas) => _prompt.spriteAsset = atlas;

    public void Show(ChatState state)
    {
        int count = state.IsTyping ? Math.Min(state.Lines.Count, MaxRows) : state.Shown;
        bool isShown = state.IsTyping || count > 0;
        Ui.SetActive(_root, isShown);
        if (!isShown) return;

        Place(state.IsInLevel);
        int last = state.Lines.Count - 1 - (state.IsTyping ? state.Scroll : 0);
        float width = state.IsTyping ? Width : 0f;
        float alpha = state.IsTyping ? 1f : 0f;
        float top = ListBottom;

        for (var index = 0; index < _rows.Count; index++)
        {
            int item = last - index;
            bool isUsed = index < count && item >= 0;
            _rows[index].SetActive(isUsed);
            if (!isUsed) continue;

            ChatLine line = state.Lines[item];
            float age = state.Now - line.At;
            float lineAlpha = state.IsTyping ? 1f : Mathf.Clamp01((state.ShowSeconds - age) / FadeSeconds);
            Vector2 size = _rows[index].Show(line, top, lineAlpha);
            width = Math.Max(width, size.x);
            top += size.y;
            alpha = Math.Max(alpha, lineAlpha);
        }

        float bottom = state.IsTyping ? 0f : ListBottom;

        PinBottom(_backdrop.rectTransform, -Padding, bottom - Padding, width + 2f * Padding,
            top - bottom + 2f * Padding);
        _backdrop.color = new Color(0f, 0f, 0f, BackdropAlpha * alpha);

        Ui.SetActive(_input, state.IsTyping);
        Ui.SetActive(_prompt, state.IsTyping);

        bool hasScroll = state.IsTyping && state.Lines.Count > MaxRows;

        Ui.SetActive(_scrollTrack, hasScroll);
        Ui.SetActive(_scrollThumb, hasScroll);
        if (!state.IsTyping) return;

        Ui.SetText(_prompt, state.Prompt, ref _shownPrompt);

        PinBottom(_prompt.rectTransform, Inset, 0f, Width, PromptHeight);
        PinBottom(_input, 0f, PromptHeight, Width, InputHeight);
        ShowTyped(state);
        if (!hasScroll) return;

        float listHeight = top - ListBottom;
        float thumbHeight = listHeight * MaxRows / state.Lines.Count;
        float maxScroll = state.Lines.Count - MaxRows;
        float thumbBottom = ListBottom + (listHeight - thumbHeight) * (state.Scroll / Math.Max(1f, maxScroll));

        PinBottom(_scrollTrack.rectTransform, Width + Padding - 5f, ListBottom, 3f, listHeight);
        PinBottom(_scrollThumb.rectTransform, Width + Padding - 5f, thumbBottom, 3f, thumbHeight);
    }

    private void ShowTyped(ChatState state)
    {
        ChatTyping typing = state.Typing;
        const float room = Width - 2f * Inset;

        if (!_isMeasured && _inputText.isActiveAndEnabled)
        {
            MeasureLetters(room);
            _shownTyping = null;
        }

        if (_shownTyping != typing)
        {
            _shownTyping = typing;
            string text = typing.Text;
            _inputText.text = text;
            _caretX = WidthOf(text[..typing.Cursor]);
            _typedWidth = WidthOf(text);
            _shift = Math.Clamp(_shift, Math.Max(0f, _caretX - room), _caretX);

            PinBottom(_inputText.rectTransform, Inset - _shift, 0f, Math.Max(room, _typedWidth + Inset),
                InputHeight);
            PinBottom(_caret.rectTransform, Inset - _shift + _caretX, _markBottom, CaretWidth, _markHeight);
            ShowSelection(text, typing.SelectionStart, typing.SelectionEnd);
        }

        Ui.SetActive(_caret, TextTyping.IsCaretOn(state.Now));
    }

    private void ShowSelection(string text, int start, int end)
    {
        Ui.SetActive(_selection, start != end);
        if (start == end) return;

        float left = WidthOf(text[..start]);
        PinBottom(_selection.rectTransform, Inset - _shift + left, _markBottom, WidthOf(text[..end]) - left,
            _markHeight);
    }

    private void MeasureLetters(float room)
    {
        _isMeasured = true;
        PinBottom(_inputText.rectTransform, Inset, 0f, room, InputHeight);
        _inputText.text = "H";
        _inputText.ForceMeshUpdate();
        if (_inputText.textInfo.characterCount == 0) return;

        TMP_CharacterInfo letter = _inputText.textInfo.characterInfo[0];
        _markBottom = letter.baseLine - _inputText.rectTransform.rect.yMin - MarkMargin;
        _markHeight = letter.topRight.y - letter.baseLine + 2f * MarkMargin;
    }

    private float WidthOf(string text) =>
        _inputText.GetPreferredValues(text + ".").x - _inputText.GetPreferredValues(".").x;

    private void Place(bool isInLevel)
    {
        var position = new Vector2(Left + Padding, (isInLevel ? LevelBottom : MenuBottom) + Padding);
        if (_root.anchoredPosition != position) _root.anchoredPosition = position;
    }

    private static TextMeshProUGUI Text(Transform parent, TextMeshProUGUI style) =>
        Ui.CreateLabel(parent, style, TextAlignmentOptions.MidlineLeft, style.fontSize * TextScale);

    private static void PinBottom(RectTransform rect, float x, float y, float width, float height)
    {
        Ui.Anchor(rect, Vector2.zero, Vector2.zero);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x, y);
    }

    private sealed class Row
    {
        private readonly RectTransform _rect;
        private readonly TextMeshProUGUI _text;
        private float _lineHeight;
        private ChatLine? _shownLine;
        private Vector2 _size;

        public Row(Transform root, TextMeshProUGUI style)
        {
            _rect = Ui.CreateBox(root, "Line");
            _text = Text(_rect, style);
            _text.enableWordWrapping = true;
            _text.overflowMode = TextOverflowModes.Overflow;
            RectTransform text = _text.rectTransform;
            Ui.Stretch(text);
            text.offsetMin = new Vector2(Inset, 0f);
            text.offsetMax = new Vector2(-Inset, 0f);
        }

        public void SetActive(bool isActive) => Ui.SetActive(_rect, isActive);

        public Vector2 Show(ChatLine line, float y, float alpha)
        {
            if (_shownLine != line)
            {
                _shownLine = line;
                string text = line.IsNotice
                    ? $"<color=#FFFFFF99>{line.Text}</color>"
                    : $"<color={Ui.OrangeHex}>{line.Name}</color>  {line.Text}";
                _text.text = text;

                const float inner = Width - 2f * Inset;
                float width = Math.Min(Width, _text.GetPreferredValues(text).x + 2f * Inset);
                if (_lineHeight <= 0f) _lineHeight = _text.GetPreferredValues("A").y;

                float wrapped = _text.GetPreferredValues(text, inner, 0f).y;
                _size = new Vector2(width, RowHeight + Math.Max(0f, wrapped - _lineHeight));
            }

            PinBottom(_rect, 0f, y, _size.x, _size.y);

            _text.alpha = alpha;
            return _size;
        }
    }
}
