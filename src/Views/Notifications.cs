using System.Text.RegularExpressions;
using Il2CppTMPro;
using LmdTogether.Core;
using UnityEngine;
using UnityEngine.UI;

namespace LmdTogether.Views;

internal static class Notifications
{
    private const float ShownSeconds = 6f;
    private const float MaxStepSeconds = 0.1f;
    private const int MaxShown = 3;
    private const float Top = 140f;
    private const float Gap = 6f;
    private const int HorizontalPadding = 24;
    private const int VerticalPadding = 14;

    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly List<(string Text, float SecondsLeft)> Shown = new();

    private static Panel[] _panels = Array.Empty<Panel>();
    private static string _menuNotification = string.Empty;

    public static void Show(string notice, bool isQuiet = false)
    {
        if (!isQuiet) Log.Info(Tags.Replace(notice, string.Empty));

        Shown.Insert(0, (notice, ShownSeconds));
        if (Shown.Count > MaxShown) Shown.RemoveAt(MaxShown);
    }

    public static void ShowInMenu(string notice)
    {
        Log.Info(Tags.Replace(notice, string.Empty));
        _menuNotification = notice;
    }

    public static void ShowMenuNotification()
    {
        if (_menuNotification.Length == 0) return;

        Show(_menuNotification, isQuiet: true);
        _menuNotification = string.Empty;
    }

    public static void Build(Transform root, TextMeshProUGUI style) =>
        _panels = Enumerable.Range(0, MaxShown).Select(_ => new Panel(root, style)).ToArray();

    public static void UseSprites(TMP_SpriteAsset atlas)
    {
        foreach (Panel panel in _panels)
        {
            panel.UseSprites(atlas);
        }
    }

    public static void Update(bool canShow, bool isHidden)
    {
        if (canShow) CountDown();

        bool isShown = canShow && !isHidden;

        float top = -Top;

        for (var slot = 0; slot < _panels.Length; slot++)
        {
            Panel panel = _panels[slot];
            bool isUsed = isShown && slot < Shown.Count;

            panel.Show(isUsed ? Shown[slot].Text : string.Empty, isUsed);
            if (!isUsed) continue;

            panel.SetTop(top);
            top -= panel.Height + Gap;
        }
    }

    private static void CountDown()
    {
        float step = Mathf.Min(Time.unscaledDeltaTime, MaxStepSeconds);

        for (int index = Shown.Count - 1; index >= 0; index--)
        {
            (string text, float secondsLeft) = Shown[index];
            if (secondsLeft > step) Shown[index] = (text, secondsLeft - step);
            else Shown.RemoveAt(index);
        }
    }

    private sealed class Panel
    {
        private readonly RectTransform _rect;
        private readonly TextMeshProUGUI _text;

        private string? _shownText;

        public Panel(Transform root, TextMeshProUGUI style)
        {
            _rect = Ui.CreateBox(root, "Notification");
            var anchor = new Vector2(0.5f, 1f);
            Ui.Anchor(_rect, anchor, anchor);
            _rect.anchoredPosition = new Vector2(0f, -Top);

            GameObject backdrop = Ui.CreateBackdrop(_rect, fadesLeft: true, fadesRight: true);
            backdrop.AddComponent<LayoutElement>().ignoreLayout = true;

            VerticalLayoutGroup layout = _rect.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(HorizontalPadding, HorizontalPadding, VerticalPadding, VerticalPadding);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            ContentSizeFitter fitter = _rect.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            _text = Ui.CreateText(_rect, style, TextAlignmentOptions.Top);

            _rect.gameObject.SetActive(false);
        }

        public float Height => _rect.rect.height;

        public void SetTop(float top)
        {
            if (_rect.anchoredPosition.y != top) _rect.anchoredPosition = new Vector2(_rect.anchoredPosition.x, top);
        }

        public void UseSprites(TMP_SpriteAsset atlas) => _text.spriteAsset = atlas;

        public void Show(string text, bool isShown)
        {
            Ui.SetText(_text, text, ref _shownText);
            Ui.SetActive(_rect, isShown);
        }
    }
}
