using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LmdTogether.Views;

internal enum SpectatorButton
{
    None,
    Switch,
    Back,
}

internal sealed class SpectatorBar
{
    private const float Height = 46f;
    private const float Padding = 18f;
    private const float Gap = 24f;
    private const float Bottom = 64f;

    private readonly RectTransform _bar;
    private readonly TextButton _title;
    private readonly TextButton _switch;
    private readonly TextButton _back;

    public SpectatorBar(Transform root, TextMeshProUGUI style)
    {
        _bar = Ui.CreateBox(root, "Spectator bar");
        Ui.Anchor(_bar, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f));
        _bar.anchoredPosition = new Vector2(0f, Bottom);

        Image fill = Ui.CreateImage(_bar, "Fill", null);
        fill.color = Ui.BarColor;
        Ui.Stretch(fill.rectTransform);

        _title = new TextButton(_bar, style, "Title", TextAlignmentOptions.MidlineLeft, style.fontSize);
        _switch = new TextButton(_bar, style, "Switch", TextAlignmentOptions.MidlineLeft, style.fontSize);
        _back = new TextButton(_bar, style, "Back", TextAlignmentOptions.MidlineLeft, style.fontSize);

        _bar.gameObject.SetActive(false);
    }

    public void UseSprites(TMP_SpriteAsset atlas)
    {
        _title.UseSprites(atlas);
        _switch.UseSprites(atlas);
        _back.UseSprites(atlas);
    }

    public SpectatorButton Show(string title, string switchText, string backText, bool isShown, Vector2 mouse)
    {
        Ui.SetActive(_bar, isShown);
        if (!isShown) return SpectatorButton.None;

        _title.Show(title);
        _switch.Show(switchText);
        _back.Show(backText);

        float x = Padding;
        _title.Place(0f, x, Height);
        x += _title.Width + Gap;
        _switch.Place(0f, x, Height);
        x += _switch.Width;

        if (_back.Width > 0f)
        {
            x += Gap;
            _back.Place(0f, x, Height);
            x += _back.Width;
        }

        var size = new Vector2(x + Padding, Height);
        if (_bar.sizeDelta != size) _bar.sizeDelta = size;

        bool isOverSwitch = _switch.Hover(mouse);
        bool isOverBack = _back.Hover(mouse);
        if (isOverBack) return SpectatorButton.Back;

        return isOverSwitch ? SpectatorButton.Switch : SpectatorButton.None;
    }
}
