using Il2CppMegagon.Downhill.UI;
using Il2CppMegagon.Downhill.UI.Screens;
using LmdTogether.Core;
using LmdTogether.Views;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LmdTogether.Game;

internal static class GameDialogs
{
    private const string PopupFramePath = "Image_PopUpBackground";
    private const float DimmedAlpha = 0.3f;
    private const float OpenAlpha = 0.5f;
    private const float SearchSeconds = 1f;

    private static readonly Interval Search = new(SearchSeconds);
    private static readonly List<(Component Popup, CanvasGroup? Group)> Popups = new();

    private static int _scene;
    private static int _alphaFrame = -1;
    private static float _alpha;
    private static bool _hasStyle;

    public static bool IsOpen => Alpha > OpenAlpha;
    public static float MenuAlpha => 1f - Alpha * (1f - DimmedAlpha);

    private static float Alpha
    {
        get
        {
            if (_alphaFrame != Time.frameCount)
            {
                _alphaFrame = Time.frameCount;
                _alpha = ReadAlpha();
            }

            return _alpha;
        }
    }

    public static void TryUseStyle()
    {
        if (_hasStyle || Level.IsInLevel) return;

        GameMenu? menu = Level.Menu;
        DailyChallengesNotification? popup = menu != null ? menu.m_dailyChallengesNotification : null;
        Transform? frame = popup != null ? popup.transform.Find(PopupFramePath) : null;
        if (frame == null) return;

        Image[] layers = Enumerable.Range(0, frame.childCount)
            .Select(index => frame.GetChild(index).GetComponent<Image>())
            .Prepend(frame.GetComponent<Image>())
            .Where(image => image != null && image.enabled)
            .ToArray();
        if (layers.Length == 0) return;

        PopupWindow.UseGameStyle(layers);
        _hasStyle = true;
    }

    private static float ReadAlpha()
    {
        if (Level.IsInLevel) return 0f;

        int scene = SceneManager.GetActiveScene().handle;
        bool isStale = scene != _scene || HasLostPopup();

        if (isStale && Search.HasElapsed())
        {
            _scene = scene;
            FindPopups();
        }

        var alpha = 0f;

        foreach ((Component popup, CanvasGroup? group) in Popups)
        {
            if (popup == null || !popup.gameObject.activeInHierarchy) continue;

            alpha = Math.Max(alpha, group != null ? group.alpha : 1f);
        }

        return alpha;
    }

    private static bool HasLostPopup()
    {
        foreach ((Component popup, _) in Popups)
        {
            if (popup == null) return true;
        }

        return false;
    }

    private static void FindPopups()
    {
        Popups.Clear();
        AddPopups(Resources.FindObjectsOfTypeAll<DailyChallengesNotification>());
        AddPopups(Resources.FindObjectsOfTypeAll<SeasonResultNotification>());
        AddPopups(Resources.FindObjectsOfTypeAll<Dialog>());
    }

    private static void AddPopups<T>(IEnumerable<T> popups) where T : Component
    {
        foreach (T popup in popups)
        {
            if (popup == null || !popup.gameObject.scene.IsValid()) continue;

            Popups.Add((popup, popup.GetComponent<CanvasGroup>()));
        }
    }
}
