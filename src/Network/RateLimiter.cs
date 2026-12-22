using Steamworks;

namespace LmdTogether.Network;

internal sealed class RateLimiter
{
    private const double Tolerance = 1e-6;

    private readonly double _packetsPerSecond;
    private readonly double _bytesPerSecond;
    private readonly double _burstSeconds;
    private readonly Dictionary<SteamId, Bucket> _buckets = new();

    public RateLimiter(double packetsPerSecond, double bytesPerSecond, double burstSeconds)
    {
        _packetsPerSecond = packetsPerSecond;
        _bytesPerSecond = bytesPerSecond;
        _burstSeconds = burstSeconds;
    }

    public bool TryTake(SteamId rider, int bytes, double now)
    {
        double packetLimit = _packetsPerSecond * _burstSeconds;
        double byteLimit = _bytesPerSecond * _burstSeconds;
        if (!_buckets.TryGetValue(rider, out Bucket bucket)) bucket = new Bucket(packetLimit, byteLimit, now);

        double elapsed = Math.Max(0.0, now - bucket.At);
        double packets = Math.Min(packetLimit, bucket.Packets + elapsed * _packetsPerSecond);
        double byteBudget = Math.Min(byteLimit, bucket.Bytes + elapsed * _bytesPerSecond);
        bool isAllowed = packets >= 1.0 - Tolerance && byteBudget >= bytes - Tolerance;
        _buckets[rider] = isAllowed
            ? new Bucket(packets - 1.0, byteBudget - bytes, now)
            : new Bucket(packets, byteBudget, now);
        return isAllowed;
    }

    public void Forget(SteamId rider) => _buckets.Remove(rider);

    private readonly record struct Bucket(double Packets, double Bytes, double At);
}
