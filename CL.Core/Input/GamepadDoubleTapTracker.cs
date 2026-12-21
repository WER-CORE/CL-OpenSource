using System;

namespace CL.Core.Input;

public sealed class GamepadDoubleTapTracker
{
    public const double DefaultThresholdMs = 450.0;

    private readonly double _thresholdMs;
    private string? _lastItemKey;
    private double _lastTimestampMs;
    private bool _hasPendingTap;

    public GamepadDoubleTapTracker(double thresholdMs = DefaultThresholdMs)
    {
        _thresholdMs = thresholdMs > 0 ? thresholdMs : DefaultThresholdMs;
    }

    public bool RegisterTap(string? itemKey, double timestampMs)
    {
        if (string.IsNullOrEmpty(itemKey))
        {
            Reset();
            return false;
        }

        if (_hasPendingTap &&
            string.Equals(_lastItemKey, itemKey, StringComparison.Ordinal) &&
            timestampMs >= _lastTimestampMs &&
            (timestampMs - _lastTimestampMs) <= _thresholdMs)
        {
            Reset();
            return true;
        }

        _lastItemKey = itemKey;
        _lastTimestampMs = timestampMs;
        _hasPendingTap = true;
        return false;
    }

    public void Reset()
    {
        _lastItemKey = null;
        _lastTimestampMs = 0;
        _hasPendingTap = false;
    }
}
