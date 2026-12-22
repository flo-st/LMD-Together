using Il2CppTMPro;
using UnityEngine;

namespace LmdTogether.Views;

internal sealed class TextButton
{
    private readonly TextMeshProUGUI _text;

    private string? _shownText;
    private Vector2 _placedAt = new(float.NaN, float.NaN);

    public TextButton(Transform parent, TextMeshProUGUI style, string name, TextAlignmentOptions alignment, float size)
    {
        _text = Ui.CreateLabel(parent, style, alignment, size);
        _text.name = name;
        _text.overflowMode = TextOverflowModes.Overflow;
        _text.gameObject.SetActive(false);
    }

    public float Width { get; private set; }

    public void UseSprites(TMP_SpriteAsset atlas) => _text.spriteAsset = atlas;

    public void Show(string text)
    {
        Ui.SetActive(_text, text.Length > 0);
        if (!Ui.SetText(_text, text, ref _shownText)) return;

        Width = text.Length > 0 ? Mathf.Ceil(_text.GetPreferredValues(text).x) : 0f;
        _placedAt = new Vector2(float.NaN, float.NaN);
    }

    public void Place(float anchorX, float x, float height)
    {
        var at = new Vector2(anchorX, x);
        if (_placedAt == at) return;

        _placedAt = at;
        Ui.Pin(_text.rectTransform, anchorX, x, Width, height);
    }

    public bool Hover(Vector2 mouse)
    {
        bool isOver = Ui.IsOver(_text.rectTransform, mouse);
        Color color = isOver ? Ui.Green : Color.white;
        if (_text.color != color) _text.color = color;

        return isOver;
    }
}
