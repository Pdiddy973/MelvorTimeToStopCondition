using System;
using System.Collections.Generic;

namespace TimeToStop;

/// <summary>
/// The rate at which what is left of a goal goes down, taken between the moments it changed over the last few
/// minutes, so it follows changes in speed (a new tool, a potion running out).
/// </summary>
sealed class Estimate
{
    readonly double _window;
    readonly List<(double Time, double Left)> _changes = new();
    double _last = double.NaN;

    public Estimate(double window = 300) => _window = window;

    public void Observe(double now, double left)
    {
        if (double.IsNaN(left)) return;
        if (!double.IsNaN(_last) && left > _last) _changes.Clear();
        if (double.IsNaN(_last) || left != _last) _changes.Add((now, left));
        _last = left;
        while (_changes.Count > 3 && _changes[1].Time < now - _window) _changes.RemoveAt(0);
    }

    /// <summary>Seconds until nothing is left, counting down between changes; null until two changes are seen.</summary>
    public double? SecondsLeft(double now)
    {
        if (_changes.Count < 3) return null;
        var first = _changes[1];
        var last = _changes[^1];
        double rate = (first.Left - last.Left) / (last.Time - first.Time);
        if (!(rate > 0) || double.IsInfinity(rate)) return null;
        return Math.Max(0, last.Left / rate - (now - last.Time));
    }
}
