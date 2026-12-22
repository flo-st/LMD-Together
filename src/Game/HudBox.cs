using Il2CppTMPro;
using LmdTogether.Views;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace LmdTogether.Game;

internal sealed class HudBox
{
    private const string SplitTextPath = "Text_DeltaTime";
    private const string PersonalTimePath = "Image_PersonalTime";
    private const float SplitGap = 6f;
    private const float IconGap = 8f;
    private const float IconSize = 28f;
    private const float TextScale = 0.75f;

    private readonly GameObject _box;
    private readonly RectTransform _split;
    private readonly RectTransform _rect;
    private readonly TextMeshProUGUI _text;
    private readonly RectTransform _icon;

    private string? _shownText;

    private HudBox(Transform root, RectTransform split, string name, Icon icon)
    {
        _split = split;
        _box = Object.Instantiate(split.gameObject, root, false);
        _box.name = name;

        foreach (MonoBehaviour behaviour in _box.GetComponentsInChildren<MonoBehaviour>(true))
        {
            bool isAnimation = behaviour.GetIl2CppType().Name.Contains("Anim", StringComparison.Ordinal);
            if (isAnimation) Object.Destroy(behaviour);
        }

        _rect = _box.GetComponent<RectTransform>();
        _text = _box.transform.Find(SplitTextPath).GetComponent<TextMeshProUGUI>();
        _text.color = Color.white;
        _text.fontSize *= TextScale;
        _text.alignment = TextAlignmentOptions.Midline;
        ContentSizeFitter? fitter = _text.GetComponent<ContentSizeFitter>();
        if (fitter != null) Object.Destroy(fitter);

        RectTransform textRect = _text.rectTransform;
        Ui.Stretch(textRect);
        textRect.pivot = new Vector2(0.5f, 0.5f);
        textRect.anchoredPosition = new Vector2(-(IconGap + IconSize) / 2f, 0f);
        Transform? personalTime = _text.transform.Find(PersonalTimePath);
        if (personalTime != null) personalTime.gameObject.SetActive(false);

        RawImage image = Ui.CreateIcon(_text.transform, "Icon", IconSize);
        image.texture = Icons.Get(icon);
        _icon = image.rectTransform;
        Ui.Anchor(_icon, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f));

        _box.SetActive(false);
    }

    public bool IsShown { get; private set; }

    public static HudBox? Create(Transform root, RectTransform split, string name, Icon icon) =>
        Ui.Find<TextMeshProUGUI>(split, SplitTextPath) != null ? new HudBox(root, split, name, icon) : null;

    public void Show(string text, bool isShown, int row = 0)
    {
        bool isVisible = isShown && text.Length > 0 && _split != null;
        if (IsShown != isVisible)
        {
            IsShown = isVisible;
            _box.SetActive(isVisible);
        }

        if (!isVisible) return;

        FollowSplit(row);
        if (!Ui.SetText(_text, text, ref _shownText)) return;

        float half = _text.GetPreferredValues(text).x / 2f;
        _icon.anchoredPosition = new Vector2(half + IconGap, 0f);
    }

    private void FollowSplit(int row)
    {
        float height = _split.rect.height;
        float splitTop = _split.anchoredPosition.y + (1f - _split.pivot.y) * height;
        bool isActive = _split.gameObject.activeInHierarchy;
        float shown = isActive ? Mathf.Clamp01(1f + _split.anchoredPosition.x / _split.rect.width) : 0f;
        float top = splitTop - shown * (height + SplitGap) - row * (_rect.rect.height + SplitGap);
        var position = new Vector2(0f, top - (1f - _rect.pivot.y) * _rect.rect.height);
        if (_rect.anchoredPosition != position) _rect.anchoredPosition = position;
    }
}
