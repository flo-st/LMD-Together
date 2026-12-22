using UnityEngine;

namespace LmdTogether.Skills;

internal sealed class Cooldown
{
    private float _readyAt;
    private int _shownSeconds;
    private bool _isCounting;

    public string Text { get; private set; } = string.Empty;
    public bool IsReady => Time.unscaledTime >= _readyAt;

    public void Start(int seconds)
    {
        _readyAt = Time.unscaledTime + seconds;
        _isCounting = seconds > 0;
    }

    public void Update()
    {
        if (!_isCounting) return;

        int seconds = Math.Max(0, (int) Math.Ceiling(_readyAt - Time.unscaledTime));
        if (seconds == _shownSeconds) return;

        _shownSeconds = seconds;
        _isCounting = seconds > 0;
        Text = _isCounting ? $"{seconds / 60}:{seconds % 60:00}" : string.Empty;
    }

    public void Hide()
    {
        _isCounting = false;
        _shownSeconds = 0;
        Text = string.Empty;
    }
}
