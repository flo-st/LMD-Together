using Il2CppMegagon.Downhill.UI;
using Il2CppMegagon.Downhill.UI.Screens;
using Il2CppMegagon.Downhill.UI.Screens.Helper;
using Il2CppTMPro;
using LmdTogether.Views;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace LmdTogether.Game;

internal static class PauseMenuEntry
{
    private const string TemplateName = "ListButton_Controls";
    private const string EntryName = "ListButton_Together";
    private const string ElementsPath = "Elements";
    private const string LabelPath = "Elements/TextMeshPro Text";
    private const string Label = "Multiplayer";

    private static ButtonList? _list;
    private static GameObject? _entry;
    private static GameObject? _template;
    private static CanvasGroup? _entryFade;
    private static CanvasGroup? _templateFade;
    private static RectTransform? _entryElements;
    private static RectTransform? _templateElements;
    private static TextMeshProUGUI? _label;
    private static Button? _button;
    private static Action? _open;
    private static int _openedFrame = -1;
    private static bool _wasPauseOpen;

    public static void Install(Action open) => _open = open;

    public static void Update(string key, bool isShown)
    {
        bool isPauseOpen = Level.IsPauseOpen;
        bool hasOpened = isPauseOpen && !_wasPauseOpen;
        _wasPauseOpen = isPauseOpen;
        ButtonList? list = Level.PauseList;
        if (!isShown)
        {
            Remove();
            return;
        }

        if (!isPauseOpen || list == null) return;

        if (_entry == null || _template == null) Create(list);

        if (_entry == null || _template == null) return;

        if (hasOpened) GiveUpSelection(list.transform);

        Mirror();
        if (_label == null) return;

        string text = GameKeys.Join(Label, key);
        if (_label.text != text) _label.text = text;

        if (GameKeys.ControllerAtlas is { } atlas && _label.spriteAsset != atlas) _label.spriteAsset = atlas;
    }

    private static void Mirror()
    {
        if (_entry!.activeSelf != _template!.activeSelf) _entry.SetActive(_template.activeSelf);

        if (_entryFade != null && _templateFade != null) _entryFade.alpha = _templateFade.alpha;

        if (_entryElements != null && _templateElements != null)
        {
            _entryElements.anchoredPosition = _templateElements.anchoredPosition;
        }
    }

    private static void Create(ButtonList buttons)
    {
        Transform list = buttons.transform;
        Transform? template = list.Find(TemplateName);
        if (template == null) return;

        Transform? existing = list.Find(EntryName);
        GameObject entry = existing != null
            ? existing.gameObject
            : Object.Instantiate(template.gameObject, list, false);
        entry.name = EntryName;
        entry.transform.SetSiblingIndex(template.GetSiblingIndex() + 1);

        _list = buttons;
        _entry = entry;
        _template = template.gameObject;
        _entryFade = entry.GetComponent<CanvasGroup>();
        _templateFade = template.GetComponent<CanvasGroup>();
        _entryElements = Ui.Find<RectTransform>(entry.transform, ElementsPath);
        _templateElements = Ui.Find<RectTransform>(template, ElementsPath);
        _label = Ui.Find<TextMeshProUGUI>(entry.transform, LabelPath);
        _button = Ui.Find<Button>(entry.transform, LabelPath);

        Bind(entry);
        AddToButtonList(buttons, template, entry);
        LinkNavigation(Ui.Find<Button>(template, LabelPath));

        if (_button != null && EventSystem.current is { } events) _button.OnDeselect(new BaseEventData(events));
    }

    private static void Remove()
    {
        if (_entry == null) return;

        if (_list != null && _entry.GetComponent<ListButton>() is { } entryButton) _list.m_buttons.Remove(entryButton);

        if (_button != null)
        {
            Selectable? above = _button.navigation.selectOnUp;
            Selectable? below = _button.navigation.selectOnDown;
            if (above != null) above.navigation = Explicit(above, Up(above), below);

            if (below != null) below.navigation = Explicit(below, above, Down(below));
        }

        Object.Destroy(_entry);
        _entry = null;
        _button = null;
    }

    private static void GiveUpSelection(Transform list)
    {
        EventSystem? events = EventSystem.current;
        if (events == null || _button == null || events.currentSelectedGameObject != _button.gameObject) return;

        Transform? first = list.childCount > 0 ? list.GetChild(0).Find(LabelPath) : null;

        events.SetSelectedGameObject(first != null ? first.gameObject : null);
        _button.OnDeselect(new BaseEventData(events));
    }

    private static void AddToButtonList(ButtonList list, Transform template, GameObject entry)
    {
        ListButton? templateButton = template.GetComponent<ListButton>();
        ListButton? entryButton = entry.GetComponent<ListButton>();
        if (templateButton == null || entryButton == null) return;

        Il2CppSystem.Collections.Generic.List<ListButton> buttons = list.m_buttons;
        if (buttons.Contains(entryButton)) return;

        int index = buttons.IndexOf(templateButton);
        if (index < 0) return;

        buttons.Insert(index + 1, entryButton);
    }

    private static void LinkNavigation(Button? above)
    {
        if (above == null || _button == null) return;

        Selectable? below = Down(above);
        if (below == _button) below = _button.FindSelectableOnDown();

        above.navigation = Explicit(above, Up(above), _button);
        _button.navigation = Explicit(_button, above, below);
        if (below != null) below.navigation = Explicit(below, _button, Down(below));
    }

    private static Selectable? Up(Selectable selectable) =>
        selectable.navigation.mode == Navigation.Mode.Explicit
            ? selectable.navigation.selectOnUp
            : selectable.FindSelectableOnUp();

    private static Selectable? Down(Selectable selectable) =>
        selectable.navigation.mode == Navigation.Mode.Explicit
            ? selectable.navigation.selectOnDown
            : selectable.FindSelectableOnDown();

    private static Navigation Explicit(Selectable selectable, Selectable? up, Selectable? down)
    {
        Navigation current = selectable.navigation;
        bool isExplicit = current.mode == Navigation.Mode.Explicit;
        return new Navigation
        {
            mode = Navigation.Mode.Explicit,
            selectOnUp = up,
            selectOnDown = down,
            selectOnLeft = isExplicit ? current.selectOnLeft : selectable.FindSelectableOnLeft(),
            selectOnRight = isExplicit ? current.selectOnRight : selectable.FindSelectableOnRight(),
        };
    }

    private static void Bind(GameObject entry)
    {
        if (_button != null)
        {
            _button.onClick = new Button.ButtonClickedEvent();
            _button.onClick.AddListener(new Action(Open));
        }

        if (Ui.Find<InteractiveUIElement>(entry.transform, LabelPath) is not { } element) return;

        var activate = new EventTrigger.Entry { callback = new EventTrigger.TriggerEvent() };
        activate.callback.AddListener(new Action<BaseEventData>(_ => Open()));
        element.m_delegatesOnActivate = activate;
    }

    private static void Open()
    {
        if (_openedFrame == Time.frameCount) return;

        _openedFrame = Time.frameCount;
        _open?.Invoke();
    }
}
