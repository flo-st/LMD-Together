using HarmonyLib;
using LmdTogether.Core;
using LmdTogether.Multiplayer;
using UnityEngine;

namespace LmdTogether.Game;

internal enum TypingResult
{
    None,
    Submit,
    Cancel,
}

internal static class TextTyping
{
    private const float RepeatDelay = 0.4f;
    private const float RepeatSeconds = 0.035f;

    private static readonly KeyCode[] EditKeys =
    {
        KeyCode.Backspace, KeyCode.Delete, KeyCode.LeftArrow, KeyCode.RightArrow, KeyCode.V,
    };

    private static KeyCode _repeatKey;
    private static float _repeatAt;
    private static float _editedAt;
    private static bool _isTyped;
    private static bool _isBlocking;
    private static bool _isOwnUpdate;

    public static void Install(HarmonyLib.Harmony harmony) =>
        GamePatches.Apply(
            harmony,
            typeof(TextTyping),
            "Key block while typing",
            KeyPatch(nameof(Input.GetKeyDown)),
            KeyPatch(nameof(Input.GetKey)),
            KeyPatch(nameof(Input.GetKeyUp)),
            AxisPatch(nameof(Input.GetAxis)),
            AxisPatch(nameof(Input.GetAxisRaw)));

    public static void BeginUpdate() => _isOwnUpdate = true;

    public static void EndUpdate()
    {
        _isOwnUpdate = false;
        _isBlocking = _isTyped;
        _isTyped = false;
    }

    public static void Start()
    {
        _repeatKey = KeyCode.None;
        _editedAt = Time.unscaledTime;
        _isTyped = true;
    }

    public static bool IsCaretOn(float now) => (int) ((now - _editedAt) * 2f) % 2 == 0;

    public static TypingResult Read(ChatInput input, bool canCopy)
    {
        _isTyped = true;

        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.JoystickButton1)) return TypingResult.Cancel;

        bool isAltHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ||
                         Input.GetKey(KeyCode.AltGr);
        bool isControlHeld = (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && !isAltHeld;
        bool isShiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (isControlHeld) ReadShortcuts(input, canCopy);

        if (Input.GetKeyDown(KeyCode.Home)) input.MoveTo(0, isShiftHeld);

        if (Input.GetKeyDown(KeyCode.End)) input.MoveTo(input.Text.Length, isShiftHeld);

        if (ReadRepeatedKey() is { } key) Edit(input, key, isControlHeld, isShiftHeld);

        if (Input.anyKeyDown || _repeatKey != KeyCode.None) _editedAt = Time.unscaledTime;

        foreach (char character in Input.inputString)
        {
            if (character is '\n' or '\r') return TypingResult.Submit;

            if (!isControlHeld) input.Type(character.ToString());
        }

        return TypingResult.None;
    }

    private static void ReadShortcuts(ChatInput input, bool canCopy)
    {
        if (Input.GetKeyDown(KeyCode.A)) input.SelectAll();

        if (!canCopy || !input.HasSelection) return;

        if (Input.GetKeyDown(KeyCode.C)) GUIUtility.systemCopyBuffer = input.Selected;

        if (!Input.GetKeyDown(KeyCode.X)) return;

        GUIUtility.systemCopyBuffer = input.Selected;
        input.Type(string.Empty);
    }

    private static void Edit(ChatInput input, KeyCode key, bool isControlHeld, bool isSelecting)
    {
        switch (key)
        {
            case KeyCode.Backspace:
                input.Backspace(isControlHeld);
                break;
            case KeyCode.Delete:
                input.Delete(isControlHeld);
                break;
            case KeyCode.LeftArrow:
                input.Move(-1, isControlHeld, isSelecting);
                break;
            case KeyCode.RightArrow:
                input.Move(1, isControlHeld, isSelecting);
                break;
            case KeyCode.V when isControlHeld:
                input.Type(GUIUtility.systemCopyBuffer);
                break;
        }
    }

    private static GamePatch KeyPatch(string method) =>
        new(AccessTools.Method(typeof(Input), method, new[] { typeof(KeyCode) }), Prefix: nameof(BeforeKeyRead));

    private static GamePatch AxisPatch(string method) =>
        new(AccessTools.Method(typeof(Input), method, new[] { typeof(string) }), Prefix: nameof(BeforeAxisRead));

    private static bool BeforeKeyRead(ref bool __result)
    {
        if (!_isBlocking || _isOwnUpdate) return true;

        __result = false;
        return false;
    }

    private static bool BeforeAxisRead(ref float __result)
    {
        if (!_isBlocking || _isOwnUpdate) return true;

        __result = 0f;
        return false;
    }

    private static KeyCode? ReadRepeatedKey()
    {
        foreach (KeyCode key in EditKeys)
        {
            if (!Input.GetKeyDown(key)) continue;

            _repeatKey = key;
            _repeatAt = Time.unscaledTime + RepeatDelay;
            return key;
        }

        if (_repeatKey == KeyCode.None || !Input.GetKey(_repeatKey))
        {
            _repeatKey = KeyCode.None;
            return null;
        }

        if (Time.unscaledTime < _repeatAt) return null;

        _repeatAt = Time.unscaledTime + RepeatSeconds;
        return _repeatKey;
    }
}
