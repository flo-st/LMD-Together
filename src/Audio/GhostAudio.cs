using Il2CppFMODUnity;
using Il2CppMegagon.Downhill.Audio;
using LmdTogether.Config;
using LmdTogether.Core;
using LmdTogether.Game;
using LmdTogether.Ghosts;
using LmdTogether.Network;
using Steamworks;
using UnityEngine;

namespace LmdTogether.Audio;

internal sealed class GhostAudio
{
    private const float RetrySeconds = 5f;
    private const float BankPrepareSeconds = 1f;
    private const float EventCheckSeconds = 0.5f;

    private readonly TogetherSettings _settings;
    private readonly Dictionary<SteamId, GhostVoice> _voices = new();
    private readonly List<SteamId> _gone = new();
    private readonly GhostMix _mix = new();
    private readonly Interval _bankPrepare = new(BankPrepareSeconds);
    private readonly SoundParameter[] _keyframeParameters = new SoundParameter[SoundParameter.MaxCount];

    private Interval _eventCheck = new(EventCheckSeconds);
    private GameObject? _soundBike;
    private BikeSound? _bikeSound;
    private string? _eventPath;
    private IntPtr _eventDescription;
    private GhostSoundSource? _source;
    private string? _sourceEventPath;
    private float _retryAt;
    private int _keyframeParameterCount;

    public GhostAudio(TogetherSettings settings, HarmonyLib.Harmony harmony)
    {
        _settings = settings;
        ImpactRecorder.Install(harmony);
        FmodBanks.Install(harmony, () => _settings.IsEnabled && _settings.PlayGhostSounds);
    }

    public void WriteSounds(ref PacketWriter packet, LocalRider rider)
    {
        IntPtr instance = ReadEventPath(rider) is null ? IntPtr.Zero : FmodStudio.FindFirstInstance(_eventDescription);
        Span<SoundParameter> values = stackalloc SoundParameter[SoundParameter.MaxCount];
        int count = instance != IntPtr.Zero ? FmodStudio.ReadParameters(instance, values) : 0;
        ReadOnlySpan<SoundParameter> parameters = values[..count];

        if (rider.IsWritingKeyframe)
        {
            parameters.CopyTo(_keyframeParameters);
            _keyframeParameterCount = count;
        }

        ReadOnlySpan<SoundParameter> keyframe = rider.IsWritingKeyframe
            ? ReadOnlySpan<SoundParameter>.Empty
            : _keyframeParameters.AsSpan(0, _keyframeParameterCount);
        SoundParameter.Write(ref packet, parameters, keyframe);
        ImpactRecorder.Write(ref packet, rider.Position);
    }

    public void Update(Dictionary<SteamId, GhostRider> ghosts, LocalRider? rider, bool isWatching)
    {
        try
        {
            if (!_settings.PlayGhostSounds || !Level.IsInLevel || rider is null)
            {
                Stop();
                return;
            }

            FmodBanks.Update();

            bool hasMixChanged = _mix.Refresh(isWatching);
            if (!_mix.IsScanned || Time.unscaledTime < _retryAt || GetSource(rider) is not { } source) return;

            if (ghosts.Count == 0) Stop();
            else UpdateVoices(ghosts, source, hasMixChanged, ReadListener(rider, isWatching));
        }
        catch (Exception error)
        {
            Log.Warning($"Ghost sound stopped ({error.GetBaseException().Message})");
            Stop();
            _retryAt = Time.unscaledTime + RetrySeconds;
        }
        finally
        {
            foreach (GhostRider ghost in ghosts.Values)
            {
                ghost.Sounds.Clear();
            }
        }
    }

    public void Stop()
    {
        foreach (GhostVoice voice in _voices.Values)
        {
            voice.Release();
        }

        _voices.Clear();
    }

    private static FmodAttributes? ReadListener(LocalRider rider, bool isWatching)
    {
        Camera? camera = rider.Camera;

        if (isWatching && camera != null)
        {
            Transform view = camera.transform;
            return new FmodAttributes
            {
                Position = new FmodVector(view.position),
                Forward = new FmodVector(view.forward),
                Up = new FmodVector(view.up),
            };
        }

        IntPtr gameSystem = RuntimeManager.StudioSystem.handle;
        return FmodStudio.GetListenerAttributes(gameSystem, 0, out FmodAttributes heard, IntPtr.Zero) == FmodStudio.Ok
            ? heard
            : null;
    }

    private void UpdateVoices(
        Dictionary<SteamId, GhostRider> ghosts,
        GhostSoundSource source,
        bool hasMixChanged,
        FmodAttributes? listener)
    {
        ReleaseGone(ghosts);
        if (_bankPrepare.HasElapsed()) _mix.PrepareBanks(Unlocks.CurrentMountainId);

        float volume = _settings.GhostSoundVolume;

        foreach ((SteamId riderId, GhostRider? ghost) in ghosts)
        {
            if (ghost.Latest is not { } snapshot || GetReadyVoice(riderId, source) is not { } voice) continue;

            voice.Mirror(_mix, hasMixChanged);

            foreach (SoundEvent sound in ghost.Sounds)
            {
                voice.Play(sound, volume);
            }

            voice.Update(ghost, snapshot.SoundParameters, volume, listener);
        }
    }

    private void ReleaseGone(Dictionary<SteamId, GhostRider> ghosts)
    {
        _gone.Clear();

        foreach (SteamId riderId in _voices.Keys)
        {
            if (!ghosts.ContainsKey(riderId)) _gone.Add(riderId);
        }

        foreach (SteamId riderId in _gone)
        {
            _voices[riderId].Release();
            _voices.Remove(riderId);
        }
    }

    private GhostVoice? GetReadyVoice(SteamId riderId, GhostSoundSource source)
    {
        if (!_voices.TryGetValue(riderId, out GhostVoice? voice))
        {
            if (FmodBanks.PrepareAll(source.Banks)) _voices[riderId] = GhostVoice.Start(source);

            return null;
        }

        if (voice.IsReady) return voice;

        if (voice.SetupError is not { } error) return null;

        Log.Warning($"Ghost sound setup failed, retrying in {RetrySeconds:0} s ({error})");

        _voices.Remove(riderId);
        _retryAt = Time.unscaledTime + RetrySeconds;
        return null;
    }

    private GhostSoundSource? GetSource(LocalRider rider)
    {
        if (ReadEventPath(rider) is not { } eventPath) return _source;

        if (_source is not null && eventPath == _sourceEventPath) return _source;

        if (_source is not null) Stop();

        _sourceEventPath = eventPath;
        _source = _mix.FindSource(eventPath);
        if (_source is null) _retryAt = Time.unscaledTime + RetrySeconds;

        return _source;
    }

    private string? ReadEventPath(LocalRider rider)
    {
        if (_soundBike != rider.Bike)
        {
            _soundBike = rider.Bike;
            _bikeSound = rider.Bike.GetComponentInChildren<BikeSound>();
            _eventPath = null;
            _eventDescription = IntPtr.Zero;
            _eventCheck = new Interval(EventCheckSeconds);
        }

        if (_bikeSound != null && _eventCheck.HasElapsed() && _bikeSound.BikeEvent is { } path && path != _eventPath)
        {
            _eventPath = path;
            _eventDescription = RuntimeManager.GetEventDescription(path).handle;
        }

        return _eventPath;
    }
}
