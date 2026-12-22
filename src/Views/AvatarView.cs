using LmdTogether.Steam;
using Steamworks;
using UnityEngine;
using UnityEngine.UI;

namespace LmdTogether.Views;

internal sealed class AvatarView
{
    private static readonly Color Placeholder = new(0.45f, 0.5f, 0.56f, 0.9f);

    private readonly RawImage _image;

    private SteamId _riderId;

    public AvatarView(Transform parent, float size)
    {
        _image = Ui.CreateIcon(parent, "Avatar", size);
        _image.color = Placeholder;
    }

    public RectTransform Rect => _image.rectTransform;

    public void Show(SteamId riderId)
    {
        _riderId = riderId;

        Texture2D? avatar = SteamUsers.FindAvatar(riderId);
        if (_image.texture == avatar) return;

        _image.texture = avatar;
        _image.color = avatar != null ? Color.white : Placeholder;
    }

    public void Refresh()
    {
        if (_riderId.Value != 0) Show(_riderId);
    }
}
