using LmdTogether.Config;
using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Ghosts;
using LmdTogether.Network;
using LmdTogether.Views;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Skills;

internal readonly record struct KickMessage(SteamId TargetId, Vector3 Direction) : IPacketMessage
{
    public PacketType Type => PacketType.Kick;

    public void Write(ref PacketWriter packet)
    {
        packet.WriteSteamId(TargetId);
        packet.WriteSmallVector(Direction);
    }

    public static KickMessage Read(ref PacketReader packet) => new(
        packet.ReadSteamId(),
        Vector3.ClampMagnitude(packet.ReadSmallVector(), 1f));
}

internal sealed class Kicking
{
    private const float ReachMeters = 2f;
    private const float KickedFromMeters = 4f;

    private const float KickSeconds = 0.6f;
    private const float EffortVolume = 3f;
    private const float EffortAudibleMeters = 60f;

    private const float FlingMetersPerSecond = 7f;
    private const float LiftMetersPerSecond = 2.5f;
    private const float FlingSeconds = 1f;

    private readonly Action<IPacketMessage> _send;
    private readonly Cooldown _cooldown = new();

    private float _kickStartedAt = float.NegativeInfinity;
    private bool _isKickingRight;
    private float _flingUntil;
    private Vector3 _fling;

    public Kicking(Action<IPacketMessage> send)
    {
        _send = send;
    }

    public string CooldownText => _cooldown.Text;

    private bool IsKicking => Time.unscaledTime - _kickStartedAt < KickSeconds;

    public static Vector3 Flat(Vector3 direction, Vector3 fallback)
    {
        direction.y = 0f;
        return direction.sqrMagnitude > 0.0001f ? direction.normalized : fallback;
    }

    public void Update(LocalRider rider, bool isOn)
    {
        if (_flingUntil > Time.unscaledTime && rider.IsRagdolling && rider.TryFling(_fling)) _flingUntil = 0f;

        if (isOn) _cooldown.Update();
    }

    public void Kick(LocalRider rider, Dictionary<SteamId, GhostRider> ghosts, bool isRightOnScreen, LobbyRules rules)
    {
        if (rider.IsRagdolling || IsKicking || !_cooldown.IsReady) return;

        _kickStartedAt = Time.unscaledTime;
        _isKickingRight = isRightOnScreen != Level.IsMirrored;
        _cooldown.Start(rules.KickCooldownSeconds);

        GameSounds.Play(GameSounds.Effort, rider.ListenerPosition, EffortVolume);

        if (!TryFindTarget(rider, ghosts, _isKickingRight, out SteamId target, out Vector3 direction))
        {
            _send(new KickMessage(default, Vector3.zero));
            return;
        }

        GameSounds.Play(GameSounds.Hit, ghosts[target].Position);
        _send(new KickMessage(target, direction));
    }

    public void Receive(
        LocalRider rider,
        Dictionary<SteamId, GhostRider> ghosts,
        SteamId kickerId,
        KickMessage kick,
        SteamId localId)
    {
        if (!ghosts.TryGetValue(kickerId, out GhostRider? kicker)) return;

        float distance = Vector3.Distance(kicker.Position, rider.ListenerPosition);
        float volume = EffortVolume * (1f - Mathf.Clamp01(distance / EffortAudibleMeters));
        if (volume > 0f) GameSounds.Play(GameSounds.Effort, kicker.Position, volume);

        if (kick.TargetId == localId)
        {
            if (!CanBeKickedBy(rider, kicker)) return;

            KnockOff(rider, kick.Direction);
            Notifications.Show("You got kicked");
        }
        else if (ghosts.TryGetValue(kick.TargetId, out GhostRider? target))
        {
            GameSounds.Play(GameSounds.Hit, target.Position);
        }
    }

    public void Animate(LocalRider rider)
    {
        if (!IsKicking || rider.IsRagdolling) return;

        rider.KickPoser.Apply(_isKickingRight, (Time.unscaledTime - _kickStartedAt) / KickSeconds);
    }

    public void HideCooldown() => _cooldown.Hide();

    private static bool CanBeKickedBy(LocalRider rider, GhostRider kicker) =>
        !rider.IsRagdolling
        && (kicker.Position - rider.Position).sqrMagnitude <= KickedFromMeters * KickedFromMeters;

    private void KnockOff(LocalRider rider, Vector3 direction)
    {
        try
        {
            rider.Crash();

            _fling = direction * FlingMetersPerSecond + Vector3.up * LiftMetersPerSecond;
            _flingUntil = Time.unscaledTime + FlingSeconds;
        }
        catch (Exception error)
        {
            Log.Warning($"Knocking off bike failed ({error.GetBaseException().Message})");
        }
    }

    private bool TryFindTarget(
        LocalRider rider,
        Dictionary<SteamId, GhostRider> ghosts,
        bool isKickingRight,
        out SteamId target,
        out Vector3 direction)
    {
        target = default;
        direction = default;
        Vector3 position = rider.Position;
        Vector3 side = isKickingRight ? rider.Right : -rider.Right;
        float nearest = ReachMeters;

        foreach ((SteamId riderId, GhostRider ghost) in ghosts)
        {
            Vector3 offset = ghost.Position - position;
            float distance = offset.magnitude;
            if (ghost.IsRagdolling || distance >= nearest || Vector3.Dot(offset, side) <= 0f) continue;

            nearest = distance;
            target = riderId;
            direction = offset;
        }

        if (nearest >= ReachMeters) return false;

        direction = Flat(direction, side);
        return true;
    }
}
