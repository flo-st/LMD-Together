using System.Diagnostics.CodeAnalysis;
using Il2CppMegagon.Downhill;
using Il2CppMegagon.Downhill.Input;
using Il2CppMegagon.Downhill.UI.IconProvider;
using Il2CppTMPro;
using LmdTogether.Views;
using UnityEngine;

namespace LmdTogether.Game;

internal static class GameKeys
{
    private const int SubmitActionId = 5;
    private const string KeyboardAtlasPrefix = "Keyboard";

    private static readonly string[] JoystickButtonSprites =
    {
        "A", "B", "X", "Y", "LeftBumper", "RightBumper", "Back", "Start", "LeftStick", "RightStick",
    };

    private static readonly Dictionary<string, int> AtlasSprites = new(StringComparer.Ordinal);
    private static readonly Dictionary<(KeyCode Key, KeyCode ControllerKey), string> KeyTexts = new();
    private static readonly Dictionary<(string Left, string Right, string Separator), string> Joined = new();

    public static bool IsMouseMode { get; private set; }
    public static TMP_SpriteAsset? ControllerAtlas { get; private set; }

    public static string DescribeKey(KeyCode key, KeyCode controllerKey)
    {
        if (KeyTexts.TryGetValue((key, controllerKey), out string? text)) return text;

        text = Glyph(controllerKey) ?? $"<color={Ui.OrangeHex}>[{key}]</color>";

        KeyTexts[(key, controllerKey)] = text;
        return text;
    }

    public static string DescribeClickKey(KeyCode key, KeyCode controllerKey) =>
        IsMouseMode ? string.Empty : DescribeKey(key, controllerKey);

    public static string Join(string left, string right, string separator = " ")
    {
        if (Joined.TryGetValue((left, right, separator), out string? text)) return text;

        text = $"{left}{separator}{right}".Trim();

        Joined[(left, right, separator)] = text;
        return text;
    }

    public static void ReadMouseMode()
    {
        InputMethod? method = InputManager.Method_Public_Static_InputMethod_Int32_0(0);
        InputDevice device = method != null ? method.prop_InputDevice_0 : default;
        IsMouseMode = device == InputDevice.Mouse;
    }

    public static bool TryLoadNewAtlas([NotNullWhen(true)] out TMP_SpriteAsset? atlas)
    {
        RewiredIconProvider.Method_Public_Static_Void_Int32_Int32_byref_String_byref_TMP_SpriteAsset_Boolean_0(
            SubmitActionId, 0, out _, out atlas, false);
        if (atlas != null && atlas.name.StartsWith(KeyboardAtlasPrefix, StringComparison.Ordinal)) atlas = null;

        IntPtr shown = ControllerAtlas != null ? ControllerAtlas.Pointer : IntPtr.Zero;
        if ((atlas != null ? atlas.Pointer : IntPtr.Zero) == shown) return false;

        ControllerAtlas = atlas;
        AtlasSprites.Clear();
        KeyTexts.Clear();
        Joined.Clear();
        if (atlas == null) return false;

        for (var index = 0; index < atlas.spriteCharacterTable.Count; index++)
        {
            AtlasSprites[atlas.spriteCharacterTable[index].name] = index;
        }

        return true;
    }

    private static string? Glyph(KeyCode key)
    {
        int button = key - KeyCode.JoystickButton0;
        if (ControllerAtlas == null || button < 0 || button >= JoystickButtonSprites.Length) return null;

        if (!AtlasSprites.TryGetValue(JoystickButtonSprites[button], out int sprite)) return null;

        return key is KeyCode.JoystickButton6 or KeyCode.JoystickButton7
            ? $"<voffset=0.13em><size=60%><sprite={sprite}></size></voffset>"
            : $"<sprite={sprite}>";
    }
}
