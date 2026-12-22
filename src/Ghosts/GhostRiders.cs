using LmdTogether.Config;
using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Network;
using LmdTogether.Steam;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Ghosts;

internal sealed class GhostRiders
{
    private const float RetrySeconds = 5f;
    private const float LookCheckSeconds = 0.5f;
    private const float LookResendSeconds = 2f;

    private readonly TogetherSettings _settings;
    private readonly Dictionary<SteamId, GhostRider> _riders = new();
    private readonly List<SteamId> _removed = new();
    private readonly Dictionary<SteamId, float> _retryAt = new();
    private readonly Dictionary<SteamId, double> _newestSentAt = new();
    private readonly Dictionary<SteamId, RiderLook> _looks = new();
    private readonly Interval _lookCheck = new(LookCheckSeconds);
    private readonly Interval _lookResend = new(LookResendSeconds);
    private readonly Dictionary<SteamId, SnapshotKeyframe> _keyframes = new();

    private RiderLook? _sentLook;
    private int _spawnFrame = -1;

    public GhostRiders(TogetherSettings settings)
    {
        _settings = settings;
    }

    public Dictionary<SteamId, GhostRider> Riders => _riders;
    public Dictionary<SteamId, RiderLook> Looks => _looks;

    public RiderSnapshot? Read(SteamId riderId, SnapshotHeader header, ref PacketReader packet)
    {
        if (_newestSentAt.TryGetValue(riderId, out double newest) && header.SentAt <= newest) return null;

        _riders.TryGetValue(riderId, out GhostRider? ghost);
        RiderSnapshot snapshot = ghost?.TakeSpareSnapshot() ?? new RiderSnapshot();
        RiderSnapshot? latest = ghost?.Latest;

        _keyframes.TryGetValue(riderId, out SnapshotKeyframe? keyframe);
        snapshot.ReadFrom(ref packet, keyframe, latest);

        _newestSentAt[riderId] = snapshot.SentAt;

        if (snapshot.IsKeyframe)
        {
            if (keyframe is null) _keyframes[riderId] = keyframe = new SnapshotKeyframe();
            keyframe.Keep(snapshot);
        }

        return snapshot;
    }

    public void Receive(SteamId riderId, RiderSnapshot snapshot, LocalRider localRider)
    {
        if (!snapshot.IsComplete) return;

        try
        {
            if (!_riders.TryGetValue(riderId, out GhostRider? ghost))
            {
                if (_retryAt.TryGetValue(riderId, out float retryAt) && Time.unscaledTime < retryAt) return;

                if (_spawnFrame == Time.frameCount) return;

                _spawnFrame = Time.frameCount;

                RiderLook? look = _looks.TryGetValue(riderId, out RiderLook known) ? known : null;
                ghost = GhostRider.Spawn(localRider, look, _settings);
                if (ghost is null) return;

                _riders[riderId] = ghost;
            }

            if (snapshot.IsRagdolling) ghost.AddRagdolls(localRider);

            ghost.Push(snapshot);
        }
        catch (Exception error)
        {
            string reason = error.GetBaseException().Message;

            Log.Warning($"Ghost of {SteamUsers.ReadName(riderId)} failed, retrying ({reason})");
            DestroyGhost(riderId);
            _retryAt[riderId] = Time.unscaledTime + RetrySeconds;
        }
    }

    public void Render(Camera? listener, bool? hasLightsOn)
    {
        _removed.Clear();
        if (_riders.Count == 0) return;

        foreach ((SteamId riderId, GhostRider? ghost) in _riders)
        {
            if (!ghost.IsAlive || Time.unscaledTime - ghost.LastReceivedAt > RiderSnapshot.TimeoutSeconds)
            {
                _removed.Add(riderId);
                continue;
            }

            try
            {
                ghost.Render(listener, hasLightsOn);
            }
            catch (Exception error)
            {
                string name = SteamUsers.ReadName(riderId);
                Log.Warning($"Drawing ghost of {name} failed ({error.GetBaseException().Message})");
                _removed.Add(riderId);
            }
        }

        foreach (SteamId riderId in _removed)
        {
            DestroyGhost(riderId);
        }
    }

    public void SendLook(RiderConnection session, bool isInMenu)
    {
        RiderLook? look = isInMenu && _lookCheck.HasElapsed() ? RiderLook.ReadLocal() ?? _sentLook : _sentLook;
        if (look is null || (look == _sentLook && !_lookResend.HasElapsed())) return;

        _sentLook = look;

        session.SendFromRider(new LookMessage(look.Value));
    }

    public void ReceiveLook(SteamId riderId, PacketReader packet)
    {
        RiderLook look = LookMessage.Read(ref packet).Look;
        if (_looks.TryGetValue(riderId, out RiderLook known) && known == look) return;

        _looks[riderId] = look;
        DestroyGhost(riderId);
    }

    public void Remove(SteamId riderId)
    {
        _looks.Remove(riderId);
        _keyframes.Remove(riderId);
        _newestSentAt.Remove(riderId);
        DestroyGhost(riderId);
    }

    public void Forget()
    {
        Clear();
        _looks.Clear();
        _keyframes.Clear();
        _newestSentAt.Clear();
        _sentLook = null;
    }

    public void Clear()
    {
        _retryAt.Clear();

        foreach (GhostRider ghost in _riders.Values)
        {
            ghost.Destroy();
        }

        _riders.Clear();
    }

    public void DestroyGhost(SteamId riderId)
    {
        if (!_riders.Remove(riderId, out GhostRider? ghost)) return;

        ghost.Destroy();
    }
}
