using Il2CppMegagon.Downhill;
using Il2CppMegagon.Downhill.UI.Screens;
using Il2CppTMPro;
using LmdTogether.Core;
using LmdTogether.Views;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace LmdTogether.Game;

internal static class GameUi
{
    private const string SplitPath = "PlayScreen_Group/Image_DeltaTimeDisplay";
    private const int SortingOrder = 20;
    private const float HiddenAlpha = 0.1f;
    private const float GapBelowHud = 8f;
    private const float SearchSeconds = 1f;
    private const float DeviceCheckSeconds = 0.5f;
    private const float ScaleCheckSeconds = 0.5f;

    private static readonly Interval Search = new(SearchSeconds);
    private static readonly Interval DeviceCheck = new(DeviceCheckSeconds);
    private static readonly Interval ScaleCheck = new(ScaleCheckSeconds);

    private static GameObject? _root;
    private static Canvas? _canvas;
    private static CanvasScaler? _scaler;
    private static float _planeDistance = 100f;
    private static int _uiLayer;

    private static RectTransform? _hudPanel;
    private static CanvasGroup? _hudFade;
    private static Il2CppSystem.Collections.Generic.List<SelectedGoalsEntry>? _goals;
    private static RectTransform? _split;
    private static LobbyList? _lobby;
    private static NameTags? _nameTags;
    private static bool _hasRenderHook;
    private static HudBox? _kickTimer;
    private static HudBox? _bananaTimer;

    private static SpectatorBar? _spectatorBar;

    private static MenuPromptRow? _promptRow;

    public static PopupWindow Window { get; } = new();
    public static ChatView? Chat { get; private set; }
    public static Standings? Race { get; private set; }

    public static Camera? UiCamera =>
        _canvas != null && _canvas.renderMode == RenderMode.ScreenSpaceCamera ? _canvas.worldCamera : null;

    private static Canvas? GameCanvas => Safe.Read(() => UIManager.prop_Canvas_0, null);

    private static bool IsHudMirrored => _hudPanel != null && _hudPanel.localScale.x < 0f;

    public static bool TryPrepare()
    {
        if (_root != null)
        {
            BindUiCamera();
            GameDialogs.TryUseStyle();
            if (DeviceCheck.HasElapsed()) CheckDevice();
            if (ScaleCheck.HasElapsed()) MatchGameScale();

            return true;
        }

        if (!Search.HasElapsed()) return false;

        PlayScreen? play = Level.FindInScene<PlayScreen>();
        if (play == null) return false;

        CanvasGroup? panel = play.m_overallStatsPanel;
        TextMeshProUGUI? text = play.m_sectionDisplay;
        Canvas? gameCanvas = GameCanvas;
        if (panel == null || text == null || gameCanvas == null) return false;

        _hudFade = panel;
        _goals = play.m_goalDisplays;
        _split = Ui.Find<RectTransform>(play.transform, SplitPath);
        _planeDistance = gameCanvas.planeDistance;
        _uiLayer = gameCanvas.gameObject.layer;

        Build(panel.GetComponent<RectTransform>(), text);
        return true;
    }

    public static void ShowLobby(LobbyCard? card, bool isPanelShown, bool isBarShown)
    {
        if (_lobby == null || _promptRow == null || _canvas == null) return;

        BarSlot slot = isBarShown ? _promptRow.ReadBarSlot(_canvas.scaleFactor) : default;
        _lobby.Show(card, isPanelShown, isBarShown, slot, GameDialogs.MenuAlpha);
    }

    public static void ShowNameTags(List<NameTag> tags, Camera? camera)
    {
        _nameTags?.Set(tags, camera);
        if (!_hasRenderHook) PlaceNameTags();
    }

    public static bool IsWindowEntryClicked()
    {
        Vector2 mouse = Input.mousePosition;
        bool isOverHeader = _promptRow != null && _promptRow.HoverHeader(mouse);
        bool isOverLobby = _lobby != null && _lobby.IsOver(mouse);
        return (isOverHeader || isOverLobby) && !GameDialogs.IsOpen && Input.GetMouseButtonDown(0);
    }

    public static bool IsReadyPromptClicked()
    {
        bool isOver = _lobby != null && _lobby.IsPromptOver(Input.mousePosition);
        return isOver && !GameDialogs.IsOpen && Input.GetMouseButtonDown(0);
    }

    public static StandingsButton ShowStandingsButtons(string spectateText, string lobbyText)
    {
        if (Race is null) return StandingsButton.None;

        StandingsButton hovered = Race.ShowButtons(spectateText, lobbyText, Input.mousePosition);
        return Input.GetMouseButtonDown(0) ? hovered : StandingsButton.None;
    }

    public static SpectatorButton ShowSpectatorBar(string title, string switchText, string backText, bool isShown)
    {
        if (_spectatorBar is null) return SpectatorButton.None;

        SpectatorButton hovered = _spectatorBar.Show(title, switchText, backText, isShown, Input.mousePosition);
        return Input.GetMouseButtonDown(0) ? hovered : SpectatorButton.None;
    }

    public static void ShowMultiplayerHeader(string text, bool isShown)
    {
        if (_canvas != null) _promptRow?.ShowHeader(text, isShown, _canvas.scaleFactor);
    }

    public static void ShowKickTimer(string text, bool isShown) => _kickTimer?.Show(text, isShown);

    public static void ShowBananaTimer(string text, bool isShown) =>
        _bananaTimer?.Show(text, isShown, _kickTimer is { IsShown: true } ? 1 : 0);

    public static void ShowStandings(IReadOnlyList<RaceRow> rows, bool isShown)
    {
        if (Race is null) return;

        Race.Show(rows, Level.IsResultOpen, isShown);
        if (isShown && _hudPanel != null) PlaceStandings(Race, _hudPanel);
    }

    private static void Build(RectTransform panel, TextMeshProUGUI style)
    {
        _root = new GameObject("LMD-Together UI");
        Object.DontDestroyOnLoad(_root);
        _hudPanel = panel;

        _canvas = _root.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = SortingOrder;
        _root.AddComponent<GraphicRaycaster>();
        _scaler = _root.AddComponent<CanvasScaler>();
        MatchGameScale();

        Transform root = _root.transform;

        Notifications.Build(root, style);
        _lobby = new LobbyList(root, style);
        Window.Build(root, style);
        Chat = new ChatView(root, style);

        _spectatorBar = new SpectatorBar(root, style);

        _promptRow = new MenuPromptRow(root, style);

        if (_split != null)
        {
            _kickTimer = HudBox.Create(root, _split, "Kick timer", Icon.Kick);
            _bananaTimer = HudBox.Create(root, _split, "Banana timer", Icon.Banana);
        }

        Race = new Standings(root, style);
        _nameTags = new NameTags(root, style, _canvas);
        HookNameTags();
    }

    private static void MatchGameScale()
    {
        if (_scaler == null || _hudPanel == null) return;

        Canvas? canvas = GameCanvas;
        CanvasScaler? game = canvas != null ? canvas.GetComponent<CanvasScaler>() : null;
        if (game == null) return;

        _scaler.uiScaleMode = game.uiScaleMode;
        _scaler.referenceResolution = game.referenceResolution;
        _scaler.screenMatchMode = game.screenMatchMode;
        _scaler.matchWidthOrHeight = game.matchWidthOrHeight;
    }

    private static void BindUiCamera()
    {
        if (_canvas == null || _root == null) return;

        bool isCameraMode = _canvas.renderMode == RenderMode.ScreenSpaceCamera;
        bool isBound = isCameraMode && _canvas.worldCamera != null && _canvas.worldCamera.isActiveAndEnabled;
        if (isBound) return;

        if (isCameraMode) _canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        Canvas? game = GameCanvas;
        Camera? camera = game != null ? game.worldCamera : null;
        if (camera == null || !camera.isActiveAndEnabled) return;

        _root.layer = _uiLayer;
        _canvas.renderMode = RenderMode.ScreenSpaceCamera;
        _canvas.worldCamera = camera;
        _canvas.planeDistance = _planeDistance;
        _canvas.sortingOrder = SortingOrder;
    }

    private static void CheckDevice()
    {
        GameKeys.ReadMouseMode();
        if (!GameKeys.TryLoadNewAtlas(out TMP_SpriteAsset? atlas)) return;

        Notifications.UseSprites(atlas);
        Window.UseSprites(atlas);
        _lobby?.UseSprites(atlas);
        Chat?.UseSprites(atlas);
        Race?.UseSprites(atlas);
        _promptRow?.UseSprites(atlas);
        _spectatorBar?.UseSprites(atlas);
    }

    private static void PlaceStandings(Standings race, RectTransform hud)
    {
        if (!IsHudShown())
        {
            race.Place(Vector2.one, 1f, new Vector2(0f, hud.anchoredPosition.y));
            return;
        }

        float pivotX = IsHudMirrored ? 1f - hud.pivot.x : hud.pivot.x;
        float bottom = Math.Min(BottomOf(hud), GoalsBottom());
        race.Place(hud.anchorMin, pivotX, new Vector2(hud.anchoredPosition.x, bottom - GapBelowHud));
    }

    private static bool IsHudShown()
    {
        if (_hudPanel == null || !_hudPanel.gameObject.activeInHierarchy) return false;

        bool isFaded = _hudFade != null && _hudFade.alpha <= HiddenAlpha;
        return !isFaded && IsOnScreen(_hudPanel);
    }

    private static bool IsOnScreen(RectTransform rect)
    {
        Rect area = MenuPromptRow.ScreenArea(rect, 1f, UiCamera);
        return area.Overlaps(new Rect(0f, 0f, Screen.width, Screen.height), true);
    }

    private static float GoalsBottom()
    {
        if (_goals is not { Count: > 0 } goals) return float.PositiveInfinity;

        Transform? parent = goals[0] != null ? goals[0].transform.parent : null;
        RectTransform? panel = parent != null ? parent.TryCast<RectTransform>() : null;
        if (panel == null || !panel.gameObject.activeInHierarchy) return float.PositiveInfinity;

        float top = panel.anchoredPosition.y + (1f - panel.pivot.y) * panel.rect.height;
        float bottom = float.PositiveInfinity;

        for (var index = 0; index < goals.Count; index++)
        {
            SelectedGoalsEntry goal = goals[index];
            if (goal == null || !goal.gameObject.activeSelf) continue;

            bottom = Math.Min(bottom, top + BottomOf(goal.GetComponent<RectTransform>()));
        }

        return bottom;
    }

    private static float BottomOf(RectTransform rect) => rect.anchoredPosition.y - rect.pivot.y * rect.rect.height;

    private static void HookNameTags()
    {
        try
        {
            Canvas.add_willRenderCanvases(new Action(PlaceNameTags));
            _hasRenderHook = true;
        }
        catch (Exception)
        {
            _hasRenderHook = false;
        }
    }

    private static void PlaceNameTags()
    {
        try
        {
            _nameTags?.Place();
        }
        catch (Exception error)
        {
            Log.Failure("Name tags", error);
        }
    }
}
