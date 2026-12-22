using Il2CppInterop.Runtime.InteropTypes.Arrays;
using LmdTogether.Core;
using UnityEngine;

namespace LmdTogether.Views;

internal enum Icon
{
    Trophy,
    Medal,
    Flag,
    Crown,
    Kick,
    Check,
    Dot,
    Busy,
    Follow,
    Bicycle,
    Connecting,
    Lock,
    Warning,
    Bandage,
    Arrow,
    Eye,
    Banana,
}

internal static class Icons
{
    private static readonly Dictionary<Icon, Texture2D?> Loaded = new();

    public static Texture2D? Get(Icon icon)
    {
        if (Loaded.TryGetValue(icon, out Texture2D? texture)) return texture;

        texture = Load(icon.ToString().ToLowerInvariant());
        Loaded[icon] = texture;
        return texture;
    }

    public static Texture2D FromRgba(int width, int height, byte[] pixels, string name)
    {
        int rowBytes = width * 4;
        var bottomUp = new byte[pixels.Length];

        for (var row = 0; row < height; row++)
        {
            Array.Copy(pixels, row * rowBytes, bottomUp, (height - 1 - row) * rowBytes, rowBytes);
        }

        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = name };
        texture.LoadRawTextureData(new Il2CppStructArray<byte>(bottomUp));
        texture.Apply(false);
        texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return texture;
    }

    private static Texture2D? FromPng(byte[] png, string name)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = name };

        if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(png)))
        {
            Log.Warning($"Unreadable image {name}");
            return null;
        }

        texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return texture;
    }

    private static Texture2D? Load(string name)
    {
        using Stream? stream = typeof(Icons).Assembly.GetManifestResourceStream($"Icons.{name}.png");

        if (stream is null)
        {
            Log.Warning($"Missing icon {name}");
            return null;
        }

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return FromPng(memory.ToArray(), name);
    }
}
