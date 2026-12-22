using LmdTogether.Core;
using LmdTogether.Ghosts;
using LmdTogether.Network;
using UnityEngine;

namespace LmdTogether.Audio;

internal sealed class GhostVoice
{
    private const int MaxChannels = 32;

    private readonly Guid _eventId;
    private readonly HashSet<string> _banks;
    private readonly Task<(IntPtr System, int Error)> _setup;
    private readonly Dictionary<Guid, IntPtr> _mirrored = new();
    private readonly Dictionary<Guid, IntPtr> _mixers = new();
    private readonly List<Guid> _stopped = new();

    private IntPtr _instance;
    private ulong[] _parameterIds = Array.Empty<ulong>();
    private bool _hasMirrored;

    private GhostVoice(Guid eventId, HashSet<string> banks, Task<(IntPtr System, int Error)> setup)
    {
        _eventId = eventId;
        _banks = banks;
        _setup = setup;
    }

    public bool IsReady => FmodSystem != IntPtr.Zero;

    private IntPtr FmodSystem => _setup.IsCompletedSuccessfully ? _setup.Result.System : IntPtr.Zero;

    public string? SetupError
    {
        get
        {
            if (!_setup.IsCompleted || IsReady) return null;

            if (_setup.IsCompletedSuccessfully) return $"FMOD error {_setup.Result.Error}";

            return _setup.Exception?.GetBaseException().Message ?? "setup cancelled";
        }
    }

    public static GhostVoice Start(GhostSoundSource source)
    {
        BankMemory?[] banks = source.Banks.Select(FmodBanks.Reserve).ToArray();
        return new GhostVoice(source.EventId, source.Banks.ToHashSet(), Task.Run(() => Create(banks)));
    }

    public void Update(GhostRider ghost, SoundParameter[] parameters, float volume, FmodAttributes? listener)
    {
        if (_instance == IntPtr.Zero && !TryStartBike())
        {
            FmodStudio.Update(FmodSystem);
            return;
        }

        FmodStudio.SetParameters(_instance, _parameterIds, parameters, false);

        var attributes = new FmodAttributes
        {
            Position = new FmodVector(ghost.Position),
            Velocity = new FmodVector(ghost.Velocity),
            Forward = new FmodVector(ghost.Rotation * Vector3.forward),
            Up = new FmodVector(ghost.Rotation * Vector3.up),
        };

        FmodStudio.Set3DAttributes(_instance, ref attributes);
        FmodStudio.SetVolume(_instance, volume);

        if (listener is { } heard) FmodStudio.SetListenerAttributes(FmodSystem, 0, ref heard, IntPtr.Zero);

        FmodStudio.Update(FmodSystem);
    }

    public void Play(SoundEvent sound, float volume)
    {
        if (!FmodStudio.TryCreateInstance(FmodSystem, sound.EventId, out IntPtr instance)) return;

        FmodStudio.SetParameters(instance, sound.Parameters, true);

        var attributes = new FmodAttributes
        {
            Position = new FmodVector(sound.Position),
            Forward = new FmodVector(Vector3.forward),
            Up = new FmodVector(Vector3.up),
        };

        FmodStudio.Set3DAttributes(instance, ref attributes);
        FmodStudio.SetVolume(instance, volume);
        FmodStudio.Start(instance);
        FmodStudio.ReleaseInstance(instance);
    }

    public void Mirror(GhostMix mix, bool hasChanged)
    {
        if (_hasMirrored && !hasChanged) return;

        _hasMirrored = true;

        IReadOnlyList<MixVolume> volumes = mix.Volumes;

        for (var index = 0; index < volumes.Count; index++)
        {
            MixVolume volume = volumes[index];

            if (!_mixers.TryGetValue(volume.Id, out IntPtr mixer))
            {
                if (!TryFindMixer(volume, out mixer)) continue;

                _mixers[volume.Id] = mixer;
            }

            if (volume.IsVca) FmodStudio.SetVcaVolume(mixer, volume.Volume);
            else FmodStudio.SetBusVolume(mixer, volume.Volume);
        }

        IReadOnlyList<MirroredSound> active = mix.Active;

        for (var index = 0; index < active.Count; index++)
        {
            MirroredSound sound = active[index];
            if (!_mirrored.TryGetValue(sound.Id, out IntPtr instance) && !TryStart(sound, out instance)) continue;

            if (sound.IsSnapshot)
            {
                FmodStudio.SetParameterByName(instance, GhostMix.IntensityParameter, sound.Intensity, false);
                continue;
            }

            FmodStudio.SetParameters(instance, sound.Parameters, false);

            FmodAttributes attributes = sound.Attributes;

            FmodStudio.Set3DAttributes(instance, ref attributes);
        }

        StopMirroredExcept(active);
    }

    public void Release()
    {
        if (_setup.IsCompleted) ReleaseSystem(_setup);
        else _setup.ContinueWith(ReleaseSystem);
    }

    private static (IntPtr System, int Error) Create(BankMemory?[] banks)
    {
        int result = FmodStudio.CreateSystem(out IntPtr system, FmodStudio.Version);
        if (result != FmodStudio.Ok) return (IntPtr.Zero, result);

        result = FmodStudio.Initialize(system, MaxChannels, 0, 0, IntPtr.Zero);

        foreach (BankMemory? bank in banks)
        {
            if (result != FmodStudio.Ok) break;

            result = bank is { } memory ? FmodBanks.LoadInto(system, memory) : -1;
        }

        if (result == FmodStudio.Ok) result = FmodStudio.FlushCommands(system);

        if (result == FmodStudio.Ok) return (system, result);

        FmodStudio.Release(system);
        return (IntPtr.Zero, result);
    }

    private static void ReleaseSystem(Task<(IntPtr System, int Error)> setup)
    {
        if (!setup.IsCompletedSuccessfully || setup.Result.System == IntPtr.Zero) return;

        FmodStudio.Release(setup.Result.System);
    }

    private bool TryFindMixer(MixVolume volume, out IntPtr mixer)
    {
        Guid id = volume.Id;
        int result = volume.IsVca
            ? FmodStudio.GetVcaById(FmodSystem, ref id, out mixer)
            : FmodStudio.GetBusById(FmodSystem, ref id, out mixer);
        return result == FmodStudio.Ok;
    }

    private void StopMirroredExcept(IReadOnlyList<MirroredSound> active)
    {
        _stopped.Clear();

        foreach ((Guid id, IntPtr instance) in _mirrored)
        {
            if (IsActive(active, id)) continue;

            FmodStudio.Stop(instance, FmodStudio.StopAllowFadeout);
            FmodStudio.ReleaseInstance(instance);
            _stopped.Add(id);
        }

        foreach (Guid id in _stopped)
        {
            _mirrored.Remove(id);
        }
    }

    private static bool IsActive(IReadOnlyList<MirroredSound> active, Guid id)
    {
        for (var index = 0; index < active.Count; index++)
        {
            if (active[index].Id == id) return true;
        }

        return false;
    }

    private bool TryStartBike()
    {
        if (!FmodStudio.TryCreateInstance(FmodSystem, _eventId, out IntPtr instance)) return false;

        FmodStudio.Start(instance);
        _instance = instance;
        _parameterIds = FmodStudio.ReadParameterIds(instance);
        return true;
    }

    private bool TryStart(MirroredSound sound, out IntPtr instance)
    {
        instance = IntPtr.Zero;
        if (!_banks.Contains(sound.Bank) && !FmodBanks.Load(FmodSystem, sound.Bank)) return false;

        _banks.Add(sound.Bank);

        if (!FmodStudio.TryCreateInstance(FmodSystem, sound.Id, out instance)) return false;

        FmodStudio.Start(instance);
        _mirrored[sound.Id] = instance;
        return true;
    }
}
