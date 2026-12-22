using UnityEngine;

namespace LmdTogether.Core;

internal sealed class Interval
{
    private readonly float _seconds;

    private float _nextTime;

    public Interval(float seconds)
    {
        _seconds = seconds;
    }

    public bool HasElapsed()
    {
        float now = Time.unscaledTime;
        if (now < _nextTime) return false;

        _nextTime = now + _seconds;
        return true;
    }

    public bool HasElapsedAtFixedRate()
    {
        float now = Time.unscaledTime;
        if (now < _nextTime) return false;

        _nextTime = now - _nextTime > _seconds ? now + _seconds : _nextTime + _seconds;
        return true;
    }
}
