using LmdTogether.Core;
using LmdTogether.Steam;
using Steamworks;
using Steamworks.Data;

namespace LmdTogether.Network;

internal sealed class PeerLink
{
    public const int SkippedEvery = 3;

    private const int BackedUpChecks = 2;
    private const int ClearChecks = 5;
    private const int BackedUpPendingBytes = 4096;
    private const float MinDeliveredShare = 0.9f;

    private readonly Dictionary<SteamId, int> _sent = new();

    private int _backedUpChecks;
    private int _clearChecks;

    public bool IsThinned { get; private set; }

    public static bool IsBackedUp(Connection connection)
    {
        ConnectionStatus status = connection.QuickStatus();
        bool isPiledUp = status.PendingUnreliable + status.PendingReliable > BackedUpPendingBytes;
        float delivered = status.ConnectionQualityRemote;
        return isPiledUp || (delivered >= 0f && delivered < MinDeliveredShare);
    }

    public bool Check(bool isBackedUp)
    {
        _backedUpChecks = isBackedUp ? _backedUpChecks + 1 : 0;
        _clearChecks = isBackedUp ? 0 : _clearChecks + 1;

        bool isThinned = IsThinned ? _clearChecks < ClearChecks : _backedUpChecks >= BackedUpChecks;
        if (isThinned == IsThinned) return false;

        IsThinned = isThinned;
        return true;
    }

    public void Report(SteamId peer)
    {
        string state = IsThinned ? "backed up, sending less snapshots" : "back to normal";
        Log.Info($"{SteamUsers.ReadName(peer)}'s connection {state}");
    }

    public bool ShouldSkipNext(SteamId source)
    {
        if (!IsThinned) return false;

        int sent = _sent.GetValueOrDefault(source) + 1;
        _sent[source] = sent;
        return sent % SkippedEvery == 0;
    }
}
