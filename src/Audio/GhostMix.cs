using System.Collections;
using System.Diagnostics;
using Il2CppFMODUnity;
using LmdTogether.Core;
using LmdTogether.Network;

namespace LmdTogether.Audio;

internal readonly record struct MixVolume(Guid Id, bool IsVca, float Volume);

internal sealed class MirroredSound
{
    private const float FullIntensity = 100f;

    private readonly SoundParameter[] _parameters = new SoundParameter[SoundParameter.MaxCount];

    private int _parameterCount;
    private FmodAttributes _attributes;

    public MirroredSound(IntPtr description, Guid id, string bank, bool isSnapshot, bool isPause)
    {
        Description = description;
        Id = id;
        Bank = bank;
        IsSnapshot = isSnapshot;
        IsPause = isPause;
    }

    public IntPtr Description { get; }
    public Guid Id { get; }
    public string Bank { get; }
    public bool IsSnapshot { get; }
    public bool IsPause { get; }
    public float Intensity { get; private set; }
    public FmodAttributes Attributes => _attributes;
    public ReadOnlySpan<SoundParameter> Parameters => _parameters.AsSpan(0, _parameterCount);

    public void ReadFrom(IntPtr instance)
    {
        Intensity = FullIntensity;
        _parameterCount = 0;

        if (IsSnapshot)
        {
            int result = FmodStudio.GetParameterByName(instance, GhostMix.IntensityParameter, out float value, out _);
            if (result == FmodStudio.Ok) Intensity = value;
        }
        else
        {
            _parameterCount = FmodStudio.ReadParameters(instance, _parameters);
        }

        FmodStudio.Get3DAttributes(instance, out _attributes);
    }
}

internal sealed record GhostSoundSource(Guid EventId, string[] Banks);

internal sealed class GhostMix
{
    public const string IntensityParameter = "Intensity";

    private const float RefreshSeconds = 0.2f;
    private const int Playing = 0;
    private const int Sustaining = 1;
    private const int Starting = 3;
    private const double ScanBudgetMilliseconds = 1.0;
    private const string ReverbMarker = "/reverb";
    private const string PauseSnapshot = "snapshot:/pause";

    private readonly Interval _refresh = new(RefreshSeconds);
    private readonly List<MirroredSound> _active = new();
    private readonly List<MixVolume> _volumes = new();
    private Mixer[] _mixers = Array.Empty<Mixer>();
    private IntPtr[] _banks = Array.Empty<IntPtr>();
    private IntPtr[] _bankBuffer = new IntPtr[32];
    private MirroredSound[] _mirrorable = Array.Empty<MirroredSound>();
    private IntPtr[] _instances = new IntPtr[8];
    private Dictionary<IntPtr, string> _eventBanks = new();
    private string[] _candidateBanks = Array.Empty<string>();
    private IEnumerator? _scan;

    public IReadOnlyList<MirroredSound> Active => _active;
    public IReadOnlyList<MixVolume> Volumes => _volumes;
    public bool IsScanned { get; private set; }

    public GhostSoundSource? FindSource(string eventPath)
    {
        IntPtr description = RuntimeManager.GetEventDescription(eventPath).handle;
        if (FmodStudio.GetEventId(description, out Guid eventId) != FmodStudio.Ok) return null;

        IEnumerable<string> banks = _banks.Select(FmodBanks.ReadName).Where(FmodBanks.IsMaster);
        if (_eventBanks.TryGetValue(description, out string? eventBank)) banks = banks.Prepend(eventBank);

        string[] needed = banks.Distinct().ToArray();
        return needed.Length > 0 ? new GhostSoundSource(eventId, needed) : null;
    }

    public void PrepareBanks(string mountainId)
    {
        if (FmodBanks.FindRegionBank(mountainId) is not { } region) return;

        foreach (string bank in _candidateBanks)
        {
            if (bank.Equals(region, StringComparison.OrdinalIgnoreCase)) FmodBanks.Prepare(bank);
        }
    }

    public bool Refresh(bool isWatching)
    {
        if (_scan is not null && !_scan.MoveNext()) _scan = null;

        if (!_refresh.HasElapsed()) return false;

        int bankCount = FmodStudio.CopyBanks(RuntimeManager.StudioSystem.handle, ref _bankBuffer);
        ReadOnlySpan<IntPtr> banks = _bankBuffer.AsSpan(0, bankCount);

        if (!banks.SequenceEqual(_banks))
        {
            _banks = banks.ToArray();
            _scan = ScanBanks(_banks);
            _mixers = FindMixers(_banks);
        }

        _volumes.Clear();

        foreach ((IntPtr handle, Guid id, bool isVca) in _mixers)
        {
            int result = isVca
                ? FmodStudio.GetVcaVolume(handle, out float volume, out _)
                : FmodStudio.GetBusVolume(handle, out volume, out _);
            if (result == FmodStudio.Ok) _volumes.Add(new MixVolume(id, isVca, volume));
        }

        _active.Clear();

        foreach (MirroredSound sound in _mirrorable)
        {
            if (isWatching && sound.IsPause) continue;

            IntPtr instance = FindPlayingInstance(sound.Description);
            if (instance == IntPtr.Zero) continue;

            sound.ReadFrom(instance);
            _active.Add(sound);
        }

        return true;
    }

    private IEnumerator ScanBanks(IntPtr[] banks)
    {
        var mirrorable = new List<MirroredSound>();
        var eventBanks = new Dictionary<IntPtr, string>();
        var clock = Stopwatch.StartNew();

        foreach (IntPtr bank in banks)
        {
            string bankName = FmodBanks.ReadName(bank);

            foreach (IntPtr description in FmodStudio.ListEvents(bank))
            {
                if (clock.Elapsed.TotalMilliseconds > ScanBudgetMilliseconds)
                {
                    yield return null;
                    clock.Restart();
                }

                eventBanks.TryAdd(description, bankName);
                if (FindMirrorable(description, bankName) is { } sound) mirrorable.Add(sound);
            }
        }

        _mirrorable = mirrorable.ToArray();
        _eventBanks = eventBanks;
        _candidateBanks = _mirrorable.Select(sound => sound.Bank).Distinct().ToArray();
        IsScanned = true;

        FmodBanks.KeepOnly(_candidateBanks);
    }

    private static MirroredSound? FindMirrorable(IntPtr description, string bankName)
    {
        if (FmodStudio.IsSnapshot(description, out bool isSnapshot) != FmodStudio.Ok ||
            FmodStudio.GetEventId(description, out Guid id) != FmodStudio.Ok)
        {
            return null;
        }

        string path = FmodStudio.ReadEventPath(description);
        bool isMirrored = isSnapshot || path.Contains(ReverbMarker, StringComparison.OrdinalIgnoreCase);
        bool isPause = path.Equals(PauseSnapshot, StringComparison.OrdinalIgnoreCase);
        return isMirrored ? new MirroredSound(description, id, bankName, isSnapshot, isPause) : null;
    }

    private static Mixer[] FindMixers(IntPtr[] banks)
    {
        IEnumerable<Mixer> vcas = banks.SelectMany(FmodStudio.ListVcas)
            .Select(vca => new Mixer(vca, FmodStudio.GetVcaId(vca, out Guid id) == FmodStudio.Ok ? id : Guid.Empty,
                true));
        IEnumerable<Mixer> buses = banks.SelectMany(FmodStudio.ListBuses)
            .Select(bus => new Mixer(bus, FmodStudio.GetBusId(bus, out Guid id) == FmodStudio.Ok ? id : Guid.Empty,
                false));

        return vcas.Concat(buses).Where(mixer => mixer.Id != Guid.Empty).Distinct().ToArray();
    }

    private IntPtr FindPlayingInstance(IntPtr description)
    {
        int count = FmodStudio.CopyInstances(description, ref _instances);

        for (var index = 0; index < count; index++)
        {
            if (IsPlaying(_instances[index])) return _instances[index];
        }

        return IntPtr.Zero;
    }

    private static bool IsPlaying(IntPtr instance) =>
        FmodStudio.GetPlaybackState(instance, out int state) == FmodStudio.Ok
        && state is Playing or Sustaining or Starting;

    private readonly record struct Mixer(IntPtr Handle, Guid Id, bool IsVca);
}
