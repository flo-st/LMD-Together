using System.Runtime.InteropServices;
using Il2CppFMOD;
using Il2CppFMODUnity;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using LmdTogether.Core;
using UnityEngine;
using Random = System.Random;
using Task = System.Threading.Tasks.Task;

namespace LmdTogether.Audio;

internal sealed class DroneSound
{
    private const float PitchLow = 0.9f;
    private const float PitchHigh = 1.25f;
    private const float SpinUpSeconds = 0.12f;
    private const float WindFullAt = 30f;
    private const float WindEaseSeconds = 0.25f;
    private const float MotorLevel = 0.09f;
    private const float WindLevel = 0.135f;
    private const float NearMeters = 3f;
    private const float FarMeters = 70f;
    private const float PanWidth = 0.8f;
    private const float IdleThrust = 0.35f;
    private const float FullClimbSpeed = 6f;
    private const float FullThrustSpeed = 40f;
    private const float IdleMotorShare = 0.55f;
    private const float DriftRate = 3.1f;
    private const float DriftRateStep = 1.7f;
    private const float DriftAmount = 0.006f;
    private const float ChannelSpread = 0.3f;
    private const float WindPitchLow = 0.8f;
    private const float WindPitchHigh = 1.4f;
    private const float MinPanMeters = 0.01f;

    private static readonly float[] Pans = { -0.45f, 0.45f, 0.3f, -0.3f };
    private static readonly Task<(float[] Motor, float[] Wind)> Loops =
        Task.Run(() => (DroneLoops.Motor(), DroneLoops.Wind()));

    private readonly Channel[] _channels = new Channel[4];

    private static Sound _motor;
    private static Sound _wind;
    private static bool _isMade;
    private static bool _hasFailed;
    private Channel _windChannel;
    private bool _isPlaying;
    private float _time;
    private float _spin;
    private float _windNow;

    public void Update(Vector3 position, Vector3 velocity, Transform listener, float volume, bool isPaused)
    {
        if (!_isPlaying && !TryStart()) return;

        try
        {
            float deltaSeconds = isPaused ? 0f : Time.unscaledDeltaTime;
            _time += deltaSeconds;
            float speedThrust = velocity.y / FullClimbSpeed + velocity.magnitude / FullThrustSpeed;
            float thrust = Mathf.Clamp01(IdleThrust + speedThrust);
            _spin = Mathf.Lerp(_spin, thrust, 1f - Mathf.Exp(-deltaSeconds / SpinUpSeconds));
            Vector3 offset = position - listener.position;
            float distance = offset.magnitude;
            float fade = Mathf.Clamp01((FarMeters - distance) / (FarMeters - NearMeters));
            float gain = isPaused ? 0f : fade * fade * volume;
            float side = distance > MinPanMeters ? Vector3.Dot(offset / distance, listener.right) * PanWidth : 0f;

            for (var index = 0; index < _channels.Length; index++)
            {
                float drift = Mathf.Sin(_time * (DriftRate + index * DriftRateStep) + index) * DriftAmount;

                _channels[index].setFrequency(DroneLoops.Rate * Mathf.Lerp(PitchLow, PitchHigh, _spin) * (1f + drift));
                _channels[index].setVolume(MotorLevel * Mathf.Lerp(IdleMotorShare, 1f, _spin) * gain);
                _channels[index].setPan(Mathf.Clamp(side + Pans[index] * ChannelSpread, -1f, 1f));
            }

            float wind = Mathf.Clamp01(velocity.magnitude / WindFullAt);
            _windNow = Mathf.Lerp(_windNow, wind, 1f - Mathf.Exp(-deltaSeconds / WindEaseSeconds));

            _windChannel.setFrequency(DroneLoops.Rate * Mathf.Lerp(WindPitchLow, WindPitchHigh, _windNow));
            _windChannel.setVolume(WindLevel * _windNow * _windNow * gain);
            _windChannel.setPan(Mathf.Clamp(side, -1f, 1f));
        }
        catch (Exception error)
        {
            Fail(error.Message);
        }
    }

    public void Stop()
    {
        if (!_isPlaying) return;

        _isPlaying = false;

        try
        {
            foreach (Channel channel in _channels)
            {
                channel.stop();
            }

            _windChannel.stop();
        }
        catch (Exception error)
        {
            Fail(error.Message);
        }
    }

    private bool TryStart()
    {
        if (_hasFailed || !Loops.IsCompleted) return false;

        try
        {
            Il2CppFMOD.System system = RuntimeManager.CoreSystem;
            if (!_isMade) Make(system);

            var length = (uint) (DroneLoops.Rate * DroneLoops.LoopSeconds);

            for (var index = 0; index < _channels.Length; index++)
            {
                Check(system.playSound(_motor, default, true, out _channels[index]), "play");
                _channels[index].setPosition(length * (uint) index / (uint) _channels.Length, TIMEUNIT.PCM);
                _channels[index].setVolume(0f);
                _channels[index].setPaused(false);
            }

            Check(system.playSound(_wind, default, false, out _windChannel), "play");
            _windChannel.setVolume(0f);

            _spin = 0f;
            _windNow = 0f;
            _isPlaying = true;
            return true;
        }
        catch (Exception error)
        {
            Fail(error.Message);
            return false;
        }
    }

    private static void Make(Il2CppFMOD.System system)
    {
        (float[] motor, float[] wind) = Loops.Result;
        _motor = Create(system, motor);
        _wind = Create(system, wind);
        _isMade = true;
    }

    private static Sound Create(Il2CppFMOD.System system, float[] samples)
    {
        var bytes = new Il2CppStructArray<byte>(samples.Length * 2);

        for (var index = 0; index < samples.Length; index++)
        {
            var sample = (short) (samples[index] * short.MaxValue);
            bytes[index * 2] = (byte) sample;
            bytes[index * 2 + 1] = (byte) (sample >> 8);
        }

        var info = new CREATESOUNDEXINFO
        {
            cbsize = Marshal.SizeOf<CreateSoundInfoShape>(),
            length = (uint) bytes.Length,
            numchannels = 1,
            defaultfrequency = DroneLoops.Rate,
            format = SOUND_FORMAT.PCM16,
        };
        const MODE mode = MODE.OPENMEMORY | MODE.OPENRAW | MODE.LOOP_NORMAL | MODE._2D;

        Check(system.createSound(bytes, mode, ref info, out Sound sound), "create");
        return sound;
    }

    private static void Check(RESULT result, string what)
    {
        if (result != RESULT.OK) throw new InvalidOperationException($"{what} returned {result}");
    }

    private void Fail(string message)
    {
        _isPlaying = false;
        if (_hasFailed) return;

        _hasFailed = true;

        Log.Warning($"Ghost drone sound failed ({message})");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CreateSoundInfoShape
    {
        public int cbsize;
        public uint length;
        public uint fileoffset;
        public int numchannels;
        public int defaultfrequency;
        public int format;
        public uint decodebuffersize;
        public int initialsubsound;
        public int numsubsounds;
        public IntPtr inclusionlist;
        public int inclusionlistnum;
        public IntPtr pcmreadcallback;
        public IntPtr pcmsetposcallback;
        public IntPtr nonblockcallback;
        public IntPtr dlsname;
        public IntPtr encryptionkey;
        public int maxpolyphony;
        public IntPtr userdata;
        public int suggestedsoundtype;
        public IntPtr fileuseropen;
        public IntPtr fileuserclose;
        public IntPtr fileuserread;
        public IntPtr fileuserseek;
        public IntPtr fileuserasyncread;
        public IntPtr fileuserasynccancel;
        public IntPtr fileuserdata;
        public int filebuffersize;
        public int channelorder;
        public IntPtr initialsoundgroup;
        public uint initialseekposition;
        public int initialseekpostype;
        public int ignoresetfilesystem;
        public uint audioqueuepolicy;
        public uint minmidigranularity;
        public int nonblockthreadid;
        public IntPtr fsbguid;
    }
}

internal static class DroneLoops
{
    public const int Rate = 44100;
    public const float LoopSeconds = 3f;

    private const int BladePass = 165;
    private const int Harmonics = 18;
    private const float SoftAbove = 1400f;
    private const float ToneShare = 0.55f;
    private const float AirShare = 0.75f;
    private const float Chop = 0.45f;
    private const float MotorLevel = 0.3f;
    private const float WindLevel = 0.3f;
    private const int JoinSamples = Rate / 5;
    private const float Tau = MathF.PI * 2f;

    public static float[] Motor()
    {
        var count = (int) (Rate * LoopSeconds);
        var cycles = (int) (BladePass * LoopSeconds);
        var random = new Random(3);
        var tone = new float[count];
        var phases = new float[Harmonics];
        var amounts = new float[Harmonics];
        var wavers = new float[Harmonics];
        var waverPhases = new float[Harmonics];

        for (var harmonic = 0; harmonic < Harmonics; harmonic++)
        {
            int number = harmonic + 1;
            float hertz = number * (float) BladePass;
            phases[harmonic] = (float) random.NextDouble() * Tau;
            amounts[harmonic] = MathF.Pow(number, -1.15f) / (1f + hertz * hertz / (SoftAbove * SoftAbove));
            wavers[harmonic] = 1 + random.Next(4, 22);
            waverPhases[harmonic] = (float) random.NextDouble() * Tau;
        }

        var unbalanced = (float) random.NextDouble() * Tau;

        for (var index = 0; index < count; index++)
        {
            float time = (float) index / count;
            float angle = Tau * cycles * time;
            float wander = 0.35f * MathF.Sin(Tau * 5f * time + 1f) + 0.22f * MathF.Sin(Tau * 11f * time + 2.6f);
            float value = 0.12f * MathF.Sin(angle / 3f + unbalanced);

            for (var harmonic = 0; harmonic < Harmonics; harmonic++)
            {
                float waver = 1f + 0.4f * MathF.Sin(Tau * wavers[harmonic] * time + waverPhases[harmonic]);
                value += amounts[harmonic] * waver * MathF.Sin((harmonic + 1) * (angle + wander) + phases[harmonic]);
            }

            tone[index] = value;
        }

        float[] air = Noise(count, new Random(5), 0.075f, 0.3f);
        float toneScale = ToneShare / Rms(tone);
        var samples = new float[count];

        for (var index = 0; index < count; index++)
        {
            float time = (float) index / count;
            float chopped = 1f - Chop * (0.5f + 0.5f * MathF.Sin(Tau * cycles * time));
            samples[index] = tone[index] * toneScale + air[index] * chopped * AirShare;
        }

        return Finish(samples, MotorLevel);
    }

    public static float[] Wind()
    {
        var count = (int) (Rate * LoopSeconds);
        float[] samples = Noise(count, new Random(9), 0.03f, 0.2f);

        for (var index = 0; index < count; index++)
        {
            float time = (float) index / count;
            samples[index] *= 0.75f + 0.17f * MathF.Sin(Tau * 2f * time) + 0.08f * MathF.Sin(Tau * 7f * time + 1.3f);
        }

        return Finish(samples, WindLevel);
    }

    private static float[] Noise(int count, Random random, float low, float high)
    {
        var raw = new float[count + JoinSamples];
        var under = 0f;
        var over = 0f;
        var body = 0f;

        for (var index = 0; index < raw.Length; index++)
        {
            float white = (float) random.NextDouble() * 2f - 1f;
            over += (white - over) * high;
            under += (over - under) * low;
            body += (under - body) * 0.25f;
            raw[index] = (over - under) * 0.15f + body * 2.2f;
        }

        var samples = new float[count];

        Array.Copy(raw, samples, count);

        for (var index = 0; index < JoinSamples; index++)
        {
            float fade = (float) index / JoinSamples;
            samples[index] = raw[index] * fade + raw[count + index] * (1f - fade);
        }

        float rms = Rms(samples);

        for (var index = 0; index < count; index++)
        {
            samples[index] /= rms;
        }

        return samples;
    }

    private static float Rms(float[] samples)
    {
        var sum = 0.0;

        foreach (float sample in samples)
        {
            sum += sample * sample;
        }

        return (float) Math.Sqrt(sum / samples.Length);
    }

    private static float[] Finish(float[] samples, float level)
    {
        float rms = Rms(samples);

        for (var index = 0; index < samples.Length; index++)
        {
            samples[index] = MathF.Tanh(samples[index] / rms * level);
        }

        return samples;
    }
}
