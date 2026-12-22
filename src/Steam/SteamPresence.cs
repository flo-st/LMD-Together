using LmdTogether.Core;
using Steamworks;
using SteamRichPresence = Il2CppMegagon.PlatformIntegration.Standalone.Steam.SteamRichPresence;

namespace LmdTogether.Steam;

internal static class SteamPresence
{
    private const string ConnectLobbyArgument = "+connect_lobby";
    private const string ConnectKey = "connect";
    private const string GroupKey = "steam_player_group";
    private const string GroupSizeKey = "steam_player_group_size";

    private static (string Connect, string Group, string Size)? _presence;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        Type game = typeof(SteamRichPresence);

        GamePatches.Apply(harmony, typeof(SteamPresence), "Joining from the friends list",
            GamePatches.Postfix(game, nameof(SteamRichPresence.SetCurrentMenuState), nameof(Apply)),
            GamePatches.Postfix(game, nameof(SteamRichPresence.SetCurrentGameState), nameof(Apply)),
            GamePatches.Postfix(game, nameof(SteamRichPresence.SetCurrentGameStateFinished), nameof(Apply)));
    }

    public static bool TryReadLobby(string text, out SteamId lobbyId)
    {
        lobbyId = default;
        string[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int index = Array.IndexOf(parts, ConnectLobbyArgument);
        if (index < 0 || index + 1 >= parts.Length || !ulong.TryParse(parts[index + 1], out ulong id)) return false;

        lobbyId = new SteamId { Value = id };
        return true;
    }

    public static void Show(SteamId lobbyId, int memberCount)
    {
        _presence = ($"{ConnectLobbyArgument} {lobbyId.Value}", lobbyId.Value.ToString(), memberCount.ToString());
        Apply();
    }

    public static void Clear()
    {
        if (_presence is null) return;

        _presence = null;
        Write();
    }

    private static void Apply()
    {
        if (_presence is not null) Write();
    }

    private static void Write()
    {
        Set(ConnectKey, _presence?.Connect);
        Set(GroupKey, _presence?.Group);
        Set(GroupSizeKey, _presence?.Size);
    }

    private static void Set(string key, string? value)
    {
        try
        {
            SteamFriends.SetRichPresence(key, value);
        }
        catch (Exception error)
        {
            Log.Failure($"Setting Steam rich presence {key}", error);
        }
    }
}
