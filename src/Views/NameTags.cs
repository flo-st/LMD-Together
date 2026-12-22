using Il2CppTMPro;
using LmdTogether.Game;
using LmdTogether.Steam;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Views;

internal readonly record struct NameTag(SteamId RiderId, Vector3 Anchor);

internal sealed class NameTags
{
    private const float TextScale = 0.75f;
    private const float MaxMeters = 120f;
    private const float FullSizeMeters = 20f;
    private const float MinScale = 0.5f;
    private const float MaxScale = 1.2f;
    private const float SidePadding = 4f;
    private const float EndPadding = 1f;

    private readonly Transform _root;
    private readonly TextMeshProUGUI _style;
    private readonly Canvas _canvas;
    private readonly Dictionary<SteamId, Tag> _tags = new();
    private readonly List<NameTag> _wanted = new();
    private readonly HashSet<SteamId> _seen = new();
    private Camera? _camera;

    public NameTags(Transform root, TextMeshProUGUI style, Canvas canvas)
    {
        RectTransform holder = Ui.CreateBox(root, "Name tags");
        Ui.Stretch(holder);
        holder.SetAsFirstSibling();
        _root = holder;
        _style = style;
        _canvas = canvas;
    }

    public void Set(List<NameTag> tags, Camera? camera)
    {
        _wanted.Clear();
        _wanted.AddRange(tags);
        _camera = camera;
    }

    public void Place()
    {
        _seen.Clear();

        float scale = _canvas != null ? _canvas.scaleFactor : 1f;
        bool isMirrored = _wanted.Count > 0 && Level.IsMirrored;

        foreach (NameTag wanted in _wanted)
        {
            _seen.Add(wanted.RiderId);

            Tag tag = TagFor(wanted.RiderId);
            Vector3 screen = default;
            bool isVisible = _camera != null && IsVisible(_camera, wanted.Anchor, out screen);

            if (isVisible && isMirrored) screen.x = _camera!.pixelWidth - screen.x;

            tag.SetActive(isVisible);
            if (isVisible) tag.Show(SteamUsers.ReadName(wanted.RiderId), screen, scale);
        }

        foreach ((SteamId riderId, Tag tag) in _tags)
        {
            if (!_seen.Contains(riderId)) tag.SetActive(false);
        }
    }

    private static bool IsVisible(Camera camera, Vector3 anchor, out Vector3 screen)
    {
        screen = camera.WorldToScreenPoint(anchor);
        return screen.z > 0f && screen.z < MaxMeters;
    }

    private Tag TagFor(SteamId riderId)
    {
        if (_tags.TryGetValue(riderId, out Tag? existing) && existing.IsAlive) return existing;

        var tag = new Tag(_root, _style);
        _tags[riderId] = tag;
        return tag;
    }

    private sealed class Tag
    {
        private readonly RectTransform _rect;
        private readonly TextMeshProUGUI _text;
        private string _name = string.Empty;

        public Tag(Transform root, TextMeshProUGUI style)
        {
            _rect = Ui.CreateBox(root, "Name tag");
            Ui.Anchor(_rect, Vector2.zero, new Vector2(0.5f, 0f));
            Ui.CreateBackdrop(_rect, fadesLeft: false, fadesRight: false);

            _text = Ui.CreateText(_rect, style, TextAlignmentOptions.Midline);
            _text.enableAutoSizing = false;
            _text.enableWordWrapping = false;
            _text.fontSize = style.fontSize * TextScale;
            _text.color = Ui.Orange;
            Ui.Stretch(_text.rectTransform);
        }

        public bool IsAlive => _rect != null;

        public void SetActive(bool isActive) => Ui.SetActive(_rect, isActive);

        public void Show(string name, Vector3 screen, float canvasScale)
        {
            if (name != _name)
            {
                _name = name;
                _text.text = name;
                Vector2 textSize = _text.GetPreferredValues(name);
                _rect.sizeDelta = new Vector2(textSize.x + 2f * SidePadding, textSize.y + 2f * EndPadding);
            }

            _rect.anchoredPosition = new Vector2(screen.x / canvasScale, screen.y / canvasScale);
            float size = Mathf.Clamp(FullSizeMeters / screen.z, MinScale, MaxScale);
            _rect.localScale = new Vector3(size, size, 1f);
        }
    }
}
