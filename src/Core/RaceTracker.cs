using LmdTogether.Game;
using LmdTogether.Network;
using LmdTogether.Steam;
using LmdTogether.Views;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Core;

internal readonly record struct RaceStanding(
    SteamId RiderId,
    RaceProgress Progress,
    bool IsCrashed,
    string Name = "");

internal sealed class RaceTracker
{
    private const float FinishReportDelaySeconds = 3f;
    private const int MaxNameLength = 16;
    private const float TickSeconds = 0.1f;
    private const float RowsRefreshSeconds = 0.2f;

    private static readonly Comparison<RaceStanding> StandingOrder = CompareStandings;

    private readonly Dictionary<SteamId, RemoteRider> _remote = new();
    private readonly List<SteamId> _stale = new();
    private readonly List<RaceStanding> _standings = new();
    private readonly List<RaceRow> _rows = new();
    private readonly Interval _tick = new(TickSeconds);
    private readonly Interval _rowsRefresh = new(RowsRefreshSeconds);

    private TrackIdentity? _track;
    private Route? _route;
    private float _finishedAt;
    private bool _isFinishReported;

    public RaceProgress Progress { get; private set; }
    public IReadOnlyList<RaceRow> Rows => _rows;
    public uint TrackHash => _track?.Hash ?? 0;

    public void Reset()
    {
        _track = null;
        _route = null;

        _remote.Clear();
        _rows.Clear();
        ResetLocal();
    }

    public void Update(LocalRider rider, SteamId localId, SteamId hostId, bool areStandingsShown, bool isLocalShown)
    {
        if (Level.Track is not { } track || !_tick.HasElapsed()) return;

        if (!ReferenceEquals(track, _track))
        {
            if (track.Hash != TrackHash) Reset();
            _track = track;
            _route = BuildRoute(track);
        }

        if (LocalRider.TryReadRun(out RunTimes run)) UpdateLocal(rider, run);

        RemoveStaleRiders();

        if (!_rowsRefresh.HasElapsed()) return;

        _rows.Clear();
        if (!areStandingsShown) return;

        DescribeStandings(GetStandings(localId, rider.IsRagdolling, isLocalShown), localId, hostId);
    }

    public bool TryTakeFinishReport(out RaceFinish finish)
    {
        finish = new RaceFinish(TrackHash, Progress);

        if (!Progress.HasFinished || _isFinishReported || Time.unscaledTime - _finishedAt < FinishReportDelaySeconds)
        {
            return false;
        }

        _isFinishReported = true;
        return true;
    }

    public void Receive(SteamId riderId, RiderSnapshot snapshot)
    {
        if (snapshot.TrackHash == 0 || snapshot.TrackHash != TrackHash) return;

        bool isKnown = _remote.TryGetValue(riderId, out RemoteRider known);

        if (!snapshot.HasSlowParts)
        {
            RaceProgress kept = isKnown ? known.Progress : default;
            _remote[riderId] = new RemoteRider(kept, snapshot.IsRagdolling, Time.unscaledTime);
            return;
        }

        bool hasFinished = isKnown && known.Progress.HasFinished;
        RaceProgress progress = hasFinished && !snapshot.Race.HasFinished && snapshot.Race.Checkpoints > 0
            ? known.Progress
            : snapshot.Race;
        _remote[riderId] = new RemoteRider(progress, snapshot.IsRagdolling, Time.unscaledTime);
    }

    public void Receive(SteamId riderId, RaceFinish finish)
    {
        if (finish.TrackHash != TrackHash) return;

        bool isCrashed = _remote.TryGetValue(riderId, out RemoteRider known) && known.IsCrashed;
        _remote[riderId] = new RemoteRider(finish.Progress, isCrashed, Time.unscaledTime);
    }

    public void Remove(SteamId riderId) => _remote.Remove(riderId);

    public IReadOnlyList<RaceStanding> GetStandings(SteamId localId, bool isLocalCrashed, bool isLocalShown)
    {
        _standings.Clear();
        if (isLocalShown)
        {
            _standings.Add(new RaceStanding(localId, Progress, isLocalCrashed, SteamUsers.ReadName(localId)));
        }

        foreach ((SteamId riderId, RemoteRider remote) in _remote)
        {
            string name = SteamUsers.ReadName(riderId);
            _standings.Add(new RaceStanding(riderId, remote.Progress, remote.IsCrashed, name));
        }

        _standings.Sort(StandingOrder);
        return _standings;
    }

    public static int CompareStandings(RaceStanding left, RaceStanding right)
    {
        RaceProgress a = left.Progress;
        RaceProgress b = right.Progress;

        int result = b.HasFinished.CompareTo(a.HasFinished);
        if (result == 0) result = b.Checkpoints.CompareTo(a.Checkpoints);

        if (result == 0) result = Distance(a).CompareTo(Distance(b));

        if (result == 0) result = a.TimeSeconds.CompareTo(b.TimeSeconds);

        if (result == 0) result = string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);

        if (result == 0) result = left.RiderId.Value.CompareTo(right.RiderId.Value);

        return result;
    }

    public static bool IsTie(RaceProgress left, RaceProgress right) =>
        left.HasFinished && right.HasFinished && Milliseconds(left.TimeSeconds) == Milliseconds(right.TimeSeconds);

    public static bool IsUntimedFinish(RaceProgress progress) => progress.HasFinished && progress.TimeSeconds <= 0f;

    public static string DescribeSection(int passed, int sections) => $"{Math.Min(passed + 1, sections)}/{sections}";

    public static RaceMark MarkFor(int place, bool hasFinished) => place switch
    {
        _ when !hasFinished => RaceMark.None,
        1 => RaceMark.Gold,
        2 => RaceMark.Silver,
        3 => RaceMark.Bronze,
        _ => RaceMark.Flag,
    };

    private static Route? BuildRoute(TrackIdentity track)
    {
        if (track.Checkpoints is not { } positions) return null;

        var metersToFinish = new float[positions.Length];

        for (int index = positions.Length - 2; index >= 0; index--)
        {
            float sectionMeters = Vector3.Distance(positions[index], positions[index + 1]);
            metersToFinish[index] = metersToFinish[index + 1] + sectionMeters;
        }

        return new Route(positions, metersToFinish);
    }

    private void UpdateLocal(LocalRider rider, RunTimes run)
    {
        if (Level.IsResultOpen || run.IsComplete)
        {
            if (!Progress.HasFinished) _finishedAt = Time.unscaledTime;

            float time = run.TotalSeconds > 0f ? run.TotalSeconds : run.CompletedSeconds;
            if (Level.DailyTotalSeconds > 0f) time = Level.DailyTotalSeconds;

            int checkpoints = Math.Max(run.Sections, _route?.Sections ?? 0);
            Progress = new RaceProgress(checkpoints, time, 0f, HasProgress: true, HasFinished: true, Level.Crashes);
            return;
        }

        if (Progress.HasFinished)
        {
            if (run.Sections > 0) return;

            ResetLocal();
        }

        float meters = _route?.MetersToFinish(rider.Position, run.Sections) ?? 0f;
        bool hasRoute = _route is not null;
        Progress = new RaceProgress(
            run.Sections, run.CompletedSeconds, meters, hasRoute, HasFinished: false, Level.Crashes);
    }

    private void ResetLocal()
    {
        Progress = default;
        _isFinishReported = false;
    }

    private void RemoveStaleRiders()
    {
        _stale.Clear();

        foreach ((SteamId riderId, RemoteRider remote) in _remote)
        {
            if (!remote.Progress.HasFinished && Time.unscaledTime - remote.ReceivedAt > RiderSnapshot.TimeoutSeconds)
            {
                _stale.Add(riderId);
            }
        }

        foreach (SteamId riderId in _stale)
        {
            _remote.Remove(riderId);
        }
    }

    private void DescribeStandings(IReadOnlyList<RaceStanding> standings, SteamId localId, SteamId hostId)
    {
        int sections = _route is { Sections: > 1 } route && Level.HasCheckpoints ? route.Sections : 0;
        var shownPlace = 0;

        for (var index = 0; index < standings.Count; index++)
        {
            RaceStanding standing = standings[index];
            RaceProgress progress = standing.Progress;
            bool hasFinished = progress.HasFinished;
            bool isUnranked = Level.IsUntimed || IsUntimedFinish(progress);
            bool isTied = index > 0 && IsTie(standings[index - 1].Progress, progress);
            if (!isTied) shownPlace = index + 1;

            string place = progress.HasProgress || hasFinished ? $"{shownPlace}" : "-";
            RaceMark mark = MarkFor(shownPlace, hasFinished);
            if (isUnranked && hasFinished) mark = RaceMark.Flag;

            _rows.Add(new RaceRow(
                standing.RiderId,
                isUnranked ? string.Empty : place,
                Shorten(standing.Name),
                Level.IsResultOpen && hasFinished ? FormatTime(progress.TimeSeconds) : string.Empty,
                progress.Crashes,
                sections > 0 ? DescribeSection(progress.Checkpoints, sections) : string.Empty,
                mark,
                standing.RiderId == hostId,
                standing.IsCrashed && !hasFinished,
                standing.RiderId == localId));
        }
    }

    private static string Shorten(string name) =>
        name.Length <= MaxNameLength ? name : $"{name[..(MaxNameLength - 1)]}.";

    private static string FormatTime(float seconds)
    {
        if (seconds <= 0f) return string.Empty;

        var time = TimeSpan.FromSeconds(seconds);
        return $"{(int) time.TotalMinutes:00}:{time.Seconds:00}.{time.Milliseconds:000}";
    }

    private static long Milliseconds(float seconds) =>
        TimeSpan.FromSeconds(seconds).Ticks / TimeSpan.TicksPerMillisecond;

    private static float Distance(RaceProgress progress) =>
        progress.HasProgress ? progress.DistanceToFinish : float.PositiveInfinity;

    private readonly record struct RemoteRider(RaceProgress Progress, bool IsCrashed, float ReceivedAt);

    private sealed record Route(Vector3[] Positions, float[] MetersToFinishFrom)
    {
        public int Sections => Positions.Length;

        public float MetersToFinish(Vector3 position, int sectionsPassed)
        {
            int target = Math.Min(sectionsPassed, Positions.Length - 1);
            return Vector3.Distance(position, Positions[target]) + MetersToFinishFrom[target];
        }
    }
}

internal readonly record struct RaceProgress(
    int Checkpoints,
    float TimeSeconds,
    float DistanceToFinish,
    bool HasProgress,
    bool HasFinished,
    int Crashes = 0)
{
    public void Write(ref PacketWriter packet)
    {
        packet.WriteInt16(Checkpoints);
        packet.WriteSingle(TimeSeconds);
        packet.WriteSingle(DistanceToFinish);
        packet.WriteBool(HasProgress);
        packet.WriteBool(HasFinished);
        packet.WriteInt16(Crashes);
    }

    public static RaceProgress Read(ref PacketReader packet) => new(
        Math.Max(0, (int) packet.ReadInt16()),
        Sanitize(packet.ReadSingle()),
        Sanitize(packet.ReadSingle()),
        packet.ReadBool(),
        packet.ReadBool(),
        Math.Max(0, (int) packet.ReadInt16()));

    private static float Sanitize(float value) => float.IsFinite(value) ? Math.Max(0f, value) : 0f;
}

internal readonly record struct RaceFinish(uint TrackHash, RaceProgress Progress) : IPacketMessage
{
    public PacketType Type => PacketType.RaceFinished;

    public void Write(ref PacketWriter packet)
    {
        packet.WriteUInt32(TrackHash);
        Progress.Write(ref packet);
    }

    public static RaceFinish Read(ref PacketReader packet) => new(packet.ReadUInt32(), RaceProgress.Read(ref packet));
}
