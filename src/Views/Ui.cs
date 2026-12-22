using Il2CppTMPro;
using LmdTogether.Game;
using UnityEngine;
using UnityEngine.UI;

namespace LmdTogether.Views;

internal static class Ui
{
    public const float FadeWidth = 28f;
    public const string OrangeHex = "#E9AC50";

    private const int FadePixels = 32;
    private const float LineSpacing = 12f;

    public static readonly Color Orange = new(0.914f, 0.675f, 0.314f);
    public static readonly Color Red = new(0.808f, 0.196f, 0.2f);
    public static readonly Color Green = new(0.612f, 0.914f, 0.31f);
    public static readonly Color Blue = new(0.486f, 0.784f, 1f);
    public static readonly Color SteamBlue = new(0.4f, 0.753f, 0.957f);
    public static readonly Color Dim = new(0.62f, 0.62f, 0.62f);
    public static readonly Color CrashedTint = new(Red.r, Red.g, Red.b, 0.65f);
    public static readonly Color BarColor = new(0f, 0f, 0f, 0.42f);
    public static readonly Color BoxColor = new(0f, 0f, 0f, 0.5f);
    public static readonly Color ScrollTrack = new(1f, 1f, 1f, 0.15f);

    private static Texture2D? _fade;
    private static int _selectSoundFrame = -1;

    private static Texture2D? Fade => _fade != null ? _fade : _fade = BuildFade();

    public static Color NameColor(bool isLocal) => isLocal ? Color.white : Orange;

    public static void Anchor(RectTransform rect, Vector2 anchor, Vector2 pivot)
    {
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = pivot;
    }

    public static void Pin(RectTransform rect, float anchorX, float x, float width, float height) =>
        Place(rect, new Vector2(anchorX, 0.5f), new Vector2(x, 0f), new Vector2(width, height));

    public static void PinTop(RectTransform rect, float anchorX, float x, float y, float width, float height) =>
        Place(rect, new Vector2(anchorX, 1f), new Vector2(x, y), new Vector2(width, height));

    public static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    public static RectTransform CreateBox(Transform parent, string name)
    {
        var box = new GameObject(name);
        box.transform.SetParent(parent, false);
        return box.AddComponent<RectTransform>();
    }

    public static TextMeshProUGUI CreateText(Transform parent, TextMeshProUGUI style, TextAlignmentOptions alignment)
    {
        TextMeshProUGUI text = CreateBox(parent, "Text").gameObject.AddComponent<TextMeshProUGUI>();
        text.font = style.font;
        text.fontSharedMaterial = style.fontSharedMaterial;
        text.fontSize = style.fontSize;
        text.color = Color.white;
        text.lineSpacing = LineSpacing;
        text.richText = true;
        text.enableWordWrapping = false;
        text.alignment = alignment;
        text.raycastTarget = false;
        return text;
    }

    public static TextMeshProUGUI CreateLabel(Transform parent, TextMeshProUGUI style, TextAlignmentOptions alignment,
        float size)
    {
        TextMeshProUGUI text = CreateText(parent, style, alignment);
        text.fontSize = size;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }

    public static Image CreateImage(Transform parent, string name, Image? style)
    {
        Image image = CreateBox(parent, name).gameObject.AddComponent<Image>();

        if (style != null)
        {
            image.sprite = style.sprite;
            image.type = style.type;
        }

        image.raycastTarget = false;
        return image;
    }

    public static (RectTransform Box, TextMeshProUGUI Text) CreateBottomLabel(Transform root, TextMeshProUGUI style,
        string name, float pivotY, float y)
    {
        RectTransform box = CreateBox(root, name);
        Anchor(box, new Vector2(0.5f, 0f), new Vector2(0.5f, pivotY));
        box.anchoredPosition = new Vector2(0f, y);

        TextMeshProUGUI text = CreateText(box, style, TextAlignmentOptions.Midline);
        text.overflowMode = TextOverflowModes.Overflow;
        Stretch(text.rectTransform);

        box.gameObject.SetActive(false);
        return (box, text);
    }

    public static RawImage CreateIcon(Transform parent, string name, float size)
    {
        RawImage icon = CreateBox(parent, name).gameObject.AddComponent<RawImage>();
        icon.raycastTarget = false;
        icon.rectTransform.sizeDelta = new Vector2(size, size);
        return icon;
    }

    public static GameObject CreateBackdrop(Transform parent, bool fadesLeft, bool fadesRight)
    {
        RectTransform rect = CreateBox(parent, "Backdrop");
        Stretch(rect);

        Image solid = CreateImage(rect, "Solid", null);
        solid.color = BoxColor;
        Stretch(solid.rectTransform);

        if (fadesLeft) AddFade(rect, 0f);

        if (fadesRight) AddFade(rect, 1f);

        return rect.gameObject;
    }

    public static RawImage AddFade(Transform parent, float side)
    {
        RawImage fade = CreateIcon(parent, "Fade", FadeWidth);
        fade.texture = Fade;
        fade.color = BoxColor;
        if (side > 0f) fade.uvRect = new Rect(1f, 0f, -1f, 1f);

        RectTransform rect = fade.rectTransform;
        rect.anchorMin = new Vector2(side, 0f);
        rect.anchorMax = new Vector2(side, 1f);
        rect.pivot = new Vector2(1f - side, 0.5f);
        rect.sizeDelta = new Vector2(FadeWidth, 0f);
        rect.anchoredPosition = Vector2.zero;
        return fade;
    }

    public static void AddBar(Transform parent) => new Shade(parent, "Bar").Show(true, BarColor);

    public static CanvasGroup GetOrAddCanvasGroup(Component component)
    {
        CanvasGroup group = component.GetComponent<CanvasGroup>();
        return group != null ? group : component.gameObject.AddComponent<CanvasGroup>();
    }

    public static void SetActive(Component component, bool isActive)
    {
        if (component.gameObject.activeSelf != isActive) component.gameObject.SetActive(isActive);
    }

    public static bool SetText(TextMeshProUGUI label, string text, ref string? shown)
    {
        if (text == shown) return false;

        shown = text;
        label.text = text;
        return true;
    }

    public static void SetAlpha(CanvasGroup group, float alpha)
    {
        if (Math.Abs(group.alpha - alpha) > 0.001f) group.alpha = alpha;
    }

    public static T? Find<T>(Transform parent, string path) where T : Component
    {
        Transform? child = parent.Find(path);
        T? component = child != null ? child.GetComponent<T>() : null;
        return component != null ? component : null;
    }

    public static bool IsOver(RectTransform rect, Vector2 mouse) =>
        rect.gameObject.activeInHierarchy &&
        RectTransformUtility.RectangleContainsScreenPoint(rect, mouse, GameUi.UiCamera);

    public static void PlaySelectSound()
    {
        if (_selectSoundFrame == Time.frameCount) return;

        _selectSoundFrame = Time.frameCount;
        GameSounds.PlayUi(GameSounds.Select);
    }

    private static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        Anchor(rect, anchor, anchor);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
    }

    private static Texture2D? BuildFade()
    {
        var pixels = new byte[FadePixels * 4];

        for (var x = 0; x < FadePixels; x++)
        {
            float alpha = Mathf.SmoothStep(0f, 1f, (x + 0.5f) / FadePixels);
            pixels[x * 4] = 255;
            pixels[x * 4 + 1] = 255;
            pixels[x * 4 + 2] = 255;
            pixels[x * 4 + 3] = (byte) Mathf.RoundToInt(alpha * 255f);
        }

        Texture2D? fade = Icons.FromRgba(FadePixels, 1, pixels, "Row fade");
        if (fade != null) fade.wrapMode = TextureWrapMode.Clamp;

        return fade;
    }
}
