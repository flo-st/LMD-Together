using UnityEngine;
using UnityEngine.UI;

namespace LmdTogether.Views;

internal sealed class Shade
{
    private readonly GameObject _shade;
    private readonly Image _solid;
    private readonly RawImage _fade;

    public Shade(Transform parent, string name)
    {
        RectTransform rect = Ui.CreateBox(parent, name);
        _shade = rect.gameObject;
        Ui.Stretch(rect);

        _fade = Ui.AddFade(rect, 0f);
        _solid = Ui.CreateImage(rect, "Solid", null);
        Ui.Stretch(_solid.rectTransform);
    }

    public void Show(bool isShown, Color color)
    {
        if (_shade.activeSelf != isShown) _shade.SetActive(isShown);

        _solid.color = color;
        _fade.color = color;
    }
}
