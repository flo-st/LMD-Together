using Il2CppRewired;
using LmdTogether.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace LmdTogether.Game;

internal static class InputPause
{
    private static readonly KeyCode[] ReleaseKeys =
    {
        KeyCode.Escape, KeyCode.Backspace, KeyCode.Tab, KeyCode.Return, KeyCode.KeypadEnter,
        KeyCode.JoystickButton1, KeyCode.JoystickButton6, KeyCode.JoystickButton7, KeyCode.Mouse0, KeyCode.Mouse1,
    };

    private static readonly List<Player> PausedPlayers = new();
    private static readonly List<ControllerMap> PausedMaps = new();
    private static readonly Il2CppSystem.Collections.Generic.List<ControllerMap> Maps = new();
    private static readonly List<(Joystick Pad, int Up, int Down, int Left, int Right)> Dpads = new();
    private static readonly HashSet<string> Holders = new();

    private static int _releasedFrame = -10;
    private static EventSystem? _events;

    public static bool IsActive => Holders.Count > 0 || PausedPlayers.Count > 0 || PausedMaps.Count > 0;
    public static bool IsResuming => Holders.Count == 0 && IsActive;

    public static void Hold(string holder)
    {
        Holders.Add(holder);
        if (Holders.Count == 1) Pause();
    }

    public static void Release(string holder)
    {
        if (Holders.Remove(holder) && Holders.Count == 0) _releasedFrame = Time.frameCount;
    }

    public static void Update()
    {
        if (Holders.Count > 0)
        {
            Enforce();
            return;
        }

        if (!IsActive) return;

        if (Time.frameCount <= _releasedFrame + 1 || IsReleaseKeyHeld()) return;

        Resume();
    }

    public static int ReadDpad(bool isSideways = false, bool isHeld = false)
    {
        foreach ((Joystick pad, int up, int down, int left, int right) in Dpads)
        {
            if (pad == null) continue;

            if (IsPressed(pad, isSideways ? left : up, isHeld)) return -1;

            if (IsPressed(pad, isSideways ? right : down, isHeld)) return 1;
        }

        return 0;
    }

    private static bool IsPressed(Joystick pad, int button, bool isHeld) =>
        button >= 0 && (isHeld ? pad.GetButton(pad.GetButtonIndexById(button)) : pad.GetButtonDownById(button));

    private static bool IsReleaseKeyHeld()
    {
        foreach (KeyCode key in ReleaseKeys)
        {
            if (Input.GetKey(key)) return true;
        }

        return false;
    }

    private static void Pause()
    {
        Dpads.Clear();
        Enforce();

        try
        {
            Il2CppSystem.Collections.Generic.IList<Joystick> pads = ReInput.controllers.Joysticks;
            int padCount = CountOf(pads);

            for (var index = 0; index < padCount; index++)
            {
                Joystick pad = pads[index];
                if (pad == null) continue;

                Dpads.Add((pad, FindButton(pad, "Up"), FindButton(pad, "Down"), FindButton(pad, "Left"),
                    FindButton(pad, "Right")));
            }
        }
        catch (Exception error)
        {
            Log.Failure("D-pad lookup for Together popups and chat", error);
        }
    }

    private static void Enforce()
    {
        try
        {
            EventSystem? events = EventSystem.current;

            if (events != null && events.sendNavigationEvents)
            {
                events.sendNavigationEvents = false;
                _events = events;
            }

            Il2CppSystem.Collections.Generic.IList<Player> players = ReInput.players.AllPlayers;
            int playerCount = CountOf(players);

            for (var index = 0; index < playerCount; index++)
            {
                Player player = players[index];
                if (player == null) continue;

                if (player.isPlaying)
                {
                    player.isPlaying = false;
                    if (!PausedPlayers.Contains(player)) PausedPlayers.Add(player);
                }

                Maps.Clear();
                player.controllers.maps.GetAllMaps(Maps);

                for (var map = 0; map < Maps.Count; map++)
                {
                    ControllerMap controllerMap = Maps[map];
                    if (controllerMap == null || !controllerMap.enabled) continue;

                    controllerMap.enabled = false;
                    PausedMaps.Add(controllerMap);
                }
            }
        }
        catch (Exception error)
        {
            Log.Failure("Pausing game input", error);
        }
    }

    private static void Resume()
    {
        foreach (ControllerMap map in PausedMaps)
        {
            if (map != null) map.enabled = true;
        }

        foreach (Player player in PausedPlayers)
        {
            if (player != null) player.isPlaying = true;
        }

        if (_events != null) _events.sendNavigationEvents = true;

        _events = null;

        PausedMaps.Clear();
        PausedPlayers.Clear();
        Dpads.Clear();
    }

    private static int CountOf<T>(Il2CppSystem.Collections.Generic.IList<T> list) =>
        list.Cast<Il2CppSystem.Collections.Generic.ICollection<T>>().Count;

    private static int FindButton(Joystick pad, string direction)
    {
        Il2CppSystem.Collections.Generic.IList<ControllerElementIdentifier> buttons = pad.ButtonElementIdentifiers;
        int buttonCount = CountOf(buttons);

        for (var index = 0; index < buttonCount; index++)
        {
            ControllerElementIdentifier button = buttons[index];
            string name = button.name ?? string.Empty;
            bool isDpad = name.Contains("Pad", StringComparison.OrdinalIgnoreCase);
            if (isDpad && name.EndsWith(direction, StringComparison.OrdinalIgnoreCase)) return button.id;
        }

        return -1;
    }
}
