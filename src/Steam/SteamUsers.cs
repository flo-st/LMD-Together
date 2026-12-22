using LmdTogether.Core;
using LmdTogether.Views;
using Steamworks;
using UnityEngine;
using Object = UnityEngine.Object;
using SteamImage = Steamworks.Data.Image;

namespace LmdTogether.Steam;

internal static class SteamUsers
{
    private const string UnknownName = "[unknown]";
    private const float NameRetrySeconds = 1f;

    private static readonly Dictionary<SteamId, string> Names = new();
    private static readonly Dictionary<SteamId, float> NameRetryAt = new();
    private static readonly Dictionary<SteamId, Task<SteamImage?>> PendingAvatars = new();
    private static readonly Dictionary<SteamId, Texture2D?> Avatars = new();
    private static readonly Dictionary<SteamId, int> AvatarPrints = new();
    private static readonly HashSet<SteamId> StaleAvatars = new();

    public static string ReadName(SteamId id)
    {
        bool isRetryDue = NameRetryAt.TryGetValue(id, out float retryAt) && Time.unscaledTime >= retryAt;
        if (Names.TryGetValue(id, out string? cached) && !isRetryDue) return cached;

        string name = Safe.Read(() => new Friend(id).Name, string.Empty);
        bool isKnown = !string.IsNullOrWhiteSpace(name) && name != UnknownName;
        string shown = isKnown ? Defuse(name) : id.ToString();
        Names[id] = shown;

        if (isKnown) NameRetryAt.Remove(id);
        else NameRetryAt[id] = Time.unscaledTime + NameRetrySeconds;

        return shown;
    }

    public static string Defuse(string text) => text.Replace('<', '‹').Replace('>', '›');

    public static void Install() => SteamFriends.OnPersonaStateChange += OnProfileChanged;

    public static Texture2D? FindAvatar(SteamId id)
    {
        if (PendingAvatars.TryGetValue(id, out Task<SteamImage?>? task))
        {
            if (task.IsCompleted)
            {
                PendingAvatars.Remove(id);
                Store(id, task);
                if (StaleAvatars.Remove(id)) Fetch(id);
            }
        }
        else if (!Avatars.ContainsKey(id))
        {
            Fetch(id);
        }

        return Avatars.TryGetValue(id, out Texture2D? avatar) ? avatar : null;
    }

    private static void OnProfileChanged(Friend friend)
    {
        Names.Remove(friend.Id);
        if (PendingAvatars.ContainsKey(friend.Id)) StaleAvatars.Add(friend.Id);
        else if (Avatars.ContainsKey(friend.Id)) Fetch(friend.Id);
    }

    private static void Fetch(SteamId id)
    {
        try
        {
            PendingAvatars[id] = SteamFriends.GetMediumAvatarAsync(id);
        }
        catch (Exception)
        {
            Avatars.TryAdd(id, null);
        }
    }

    private static void Store(SteamId id, Task<SteamImage?> task)
    {
        Avatars.TryGetValue(id, out Texture2D? previous);

        if (!task.IsCompletedSuccessfully || task.Result is not { } image)
        {
            if (previous == null) Avatars[id] = null;
            return;
        }

        int print = Fingerprint(image);
        if (previous != null && AvatarPrints.TryGetValue(id, out int known) && known == print) return;

        Texture2D? fetched = ToTexture(id, image);
        if (fetched == null && previous != null) return;

        if (previous != null) Object.Destroy(previous);

        Avatars[id] = fetched;
        AvatarPrints[id] = print;
    }

    private static int Fingerprint(SteamImage image)
    {
        var hash = new HashCode();
        hash.AddBytes(image.Data);
        return hash.ToHashCode();
    }

    private static Texture2D? ToTexture(SteamId id, SteamImage image) =>
        Icons.FromRgba((int) image.Width, (int) image.Height, image.Data, $"Avatar {id}");
}
