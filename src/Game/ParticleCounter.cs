using UnityEngine;

namespace LmdTogether.Game;

internal sealed class ParticleCounter
{
    private readonly ParticleSystem?[] _systems;
    private readonly float[] _lastTimes;
    private readonly int[] _lastCounts;

    public ParticleCounter(params ParticleSystem?[] systems)
    {
        _systems = systems;
        _lastTimes = new float[systems.Length];
        _lastCounts = new int[systems.Length];
    }

    public byte CountNew()
    {
        var births = 0;

        for (var index = 0; index < _systems.Length; index++)
        {
            ParticleSystem? system = _systems[index];
            if (system == null) continue;

            float time = system.time;
            int count = system.particleCount;
            if (time != _lastTimes[index]) births += Math.Max(0, count - _lastCounts[index]);

            _lastTimes[index] = time;
            _lastCounts[index] = count;
        }

        return (byte) Math.Min(births, byte.MaxValue);
    }
}
