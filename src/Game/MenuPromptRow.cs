using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMegagon.Downhill.UI.Screens;
using Il2CppTMPro;
using LmdTogether.Core;
using LmdTogether.Views;
using UnityEngine;

namespace LmdTogether.Game;

internal sealed class MenuPromptRow
{
    private const float DefaultCenter = 110f;
    private const float BelowPromptsCenter = 40f;
    private const float HeaderHeight = 46f;
    private const float ZoneHeight = 160f;
    private const float DefaultRoom = 448f;
    private const float RestTolerance = 0.5f;
    private const float CornerButtonWidth = 512f;
    private const float VisibleAlpha = 0.1f;
    private const float PromptCheckSeconds = 0.25f;

    private static readonly BarSlot BelowPromptsBar = new(DefaultRoom, DefaultRoom, BelowPromptsCenter);
    private static readonly Il2CppStructArray<Vector3> Corners = new(4);

    private readonly Interval _barCheck = new(PromptCheckSeconds);
    private readonly Interval _backPromptSearch = new(PromptCheckSeconds);
    private readonly RectTransform _header;
    private readonly TextMeshProUGUI _headerText;
    private readonly CanvasGroup _headerGroup;
    private readonly Dictionary<IntPtr, float> _promptEdges = new();

    private Transform? _menuElements;
    private TextMeshProUGUI? _backPrompt;
    private BarSlot _barSlot = new(DefaultRoom, DefaultRoom, DefaultCenter);
    private bool _isHeaderPlaced;
    private float _promptCenterY = DefaultCenter;
    private string? _shownHeaderText;
    private string? _measuredHeaderText;
    private float _headerWidth;
    private float _backPromptEdge = float.NaN;

    public MenuPromptRow(Transform root, TextMeshProUGUI style)
    {
        (_header, _headerText) = Ui.CreateBottomLabel(root, style, "Multiplayer header", 0.5f, DefaultCenter);
        _header.sizeDelta = new Vector2(0f, HeaderHeight);
        _headerGroup = Ui.GetOrAddCanvasGroup(_header);
    }

    public BarSlot ReadBarSlot(float scale)
    {
        if (_barCheck.HasElapsed()) _barSlot = FindBarSlot(scale) ?? _barSlot;

        return _barSlot;
    }

    public void ShowHeader(string text, bool isShown, float scale)
    {
        Ui.SetActive(_header, isShown);
        if (!isShown) return;

        if (_backPrompt == null && _backPromptSearch.HasElapsed()) MatchBackPrompt();

        Ui.SetText(_headerText, text, ref _shownHeaderText);
        Ui.SetAlpha(_headerGroup, _isHeaderPlaced ? GameDialogs.MenuAlpha : 0f);

        float y = CustomRidesBridge.IsTabOpen ? BelowPromptsCenter : _promptCenterY;
        _header.anchoredPosition = new Vector2(0f, y);

        if (_backPrompt == null || !_backPrompt.isActiveAndEnabled) return;

        Rect area = ScreenArea(_backPrompt.rectTransform, scale, CanvasCamera(_backPrompt));
        float lastEdge = _backPromptEdge;
        _backPromptEdge = area.xMin;
        if (IsResting(area, lastEdge, scale)) PlaceHeader(_backPrompt, text, area);
    }

    public bool HoverHeader(Vector2 mouse)
    {
        bool isOver = Ui.IsOver(_header, mouse);
        Color color = isOver ? Ui.Green : Color.white;
        if (_headerText.color != color) _headerText.color = color;

        return isOver;
    }

    public void UseSprites(TMP_SpriteAsset atlas) => _headerText.spriteAsset = atlas;

    private BarSlot? FindBarSlot(float scale)
    {
        if (FindMenuElements() is not { } elements) return null;

        if (CustomRidesBridge.IsTabOpen) return BelowPromptsBar;

        Camera? camera = CanvasCamera(elements);
        float center = Screen.width / scale / 2f;
        float left = center - CornerButtonWidth;
        float right = center - CornerButtonWidth;
        if (_backPrompt == null) MatchBackPrompt();

        foreach (TextMeshProUGUI text in elements.GetComponentsInChildren<TextMeshProUGUI>(false))
        {
            bool isVisible = text.isActiveAndEnabled && text.text.Length > 0 &&
                             text.canvasRenderer.GetAlpha() >= VisibleAlpha;
            if (!isVisible) continue;

            Rect area = ScreenArea(text.rectTransform, scale, camera);
            if (area.center.y > ZoneHeight) continue;

            IntPtr key = text.Pointer;
            float lastEdge = _promptEdges.TryGetValue(key, out float edge) ? edge : float.NaN;
            _promptEdges[key] = area.xMin;
            if (!IsResting(area, lastEdge, scale)) continue;

            if (_backPrompt != null && text.Pointer == _backPrompt.Pointer) _promptCenterY = area.center.y;

            bool isLeft = area.center.x < center;
            if (isLeft) left = Math.Min(left, center - area.xMax);
            else right = Math.Min(right, area.xMin - center);
        }

        return new BarSlot(left, right, _promptCenterY);
    }

    private void MatchBackPrompt()
    {
        GameMenu? menu = Level.Menu;
        GameMenuButton? back = menu != null ? menu.m_backButton : null;
        _backPrompt = back != null ? back.GetComponentInChildren<TextMeshProUGUI>(true) : null;
        if (_backPrompt == null) return;

        _headerText.font = _backPrompt.font;
        _headerText.fontSharedMaterial = _backPrompt.fontSharedMaterial;
        _headerText.fontStyle = _backPrompt.fontStyle;
        _headerText.characterSpacing = _backPrompt.characterSpacing;
        _headerText.enableAutoSizing = false;
        _headerText.alignment = _backPrompt.alignment;
        _headerText.margin = _backPrompt.margin;
        _measuredHeaderText = null;
    }

    private void PlaceHeader(TextMeshProUGUI backPrompt, string text, Rect area)
    {
        float scale = area.height / Math.Max(1f, backPrompt.rectTransform.rect.height);
        float fontSize = backPrompt.fontSize * scale;

        if (Math.Abs(_headerText.fontSize - fontSize) > 0.01f || text != _measuredHeaderText)
        {
            _headerText.fontSize = fontSize;
            _measuredHeaderText = text;
            _headerWidth = _headerText.GetPreferredValues(text).x;
        }

        var size = new Vector2(Mathf.Round(_headerWidth), area.height);
        if (_header.sizeDelta != size) _header.sizeDelta = size;

        _promptCenterY = area.center.y;
        _isHeaderPlaced = true;
    }

    private Transform? FindMenuElements()
    {
        if (_menuElements != null) return _menuElements;

        GameMenu? menu = Level.Menu;
        GameMenuButton? back = menu != null ? menu.m_backButton : null;
        _menuElements = back != null ? back.transform.parent : null;
        return _menuElements;
    }

    private static bool IsResting(Rect area, float lastEdge, float scale) =>
        Math.Abs(area.xMin - lastEdge) <= RestTolerance && area.xMin >= 0f && area.xMax <= Screen.width / scale;

    private static Camera? CanvasCamera(Component element)
    {
        Canvas root = element.GetComponentInParent<Canvas>().rootCanvas;
        return root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
    }

    public static Rect ScreenArea(RectTransform rect, float scale, Camera? camera)
    {
        rect.GetWorldCorners(Corners);
        Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, Corners[0]) / scale;
        Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, Corners[2]) / scale;
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }
}
