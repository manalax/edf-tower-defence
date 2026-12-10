namespace Bulwark.Core;

using System;

/// <summary>Average and maximum over the last N samples (ring buffer, no allocation after construction).</summary>
public sealed class RollingStat
{
    private readonly double[] _samples;
    private int _next;
    private double _sum;

    public RollingStat(int window)
    {
        if (window <= 0) throw new ArgumentOutOfRangeException(nameof(window));
        _samples = new double[window];
    }

    public int Window => _samples.Length;

    public int Count { get; private set; }

    public double Last { get; private set; }

    public double Average => Count == 0 ? 0 : _sum / Count;

    /// <summary>Maximum of the samples currently in the window (O(window); call at display rate, not per tick).</summary>
    public double Max
    {
        get
        {
            double max = 0;
            for (int i = 0; i < Count; i++)
                if (_samples[i] > max) max = _samples[i];
            return max;
        }
    }

    public void Add(double value)
    {
        if (Count == _samples.Length) _sum -= _samples[_next];
        else Count++;
        _samples[_next] = value;
        _sum += value;
        _next = (_next + 1) % _samples.Length;
        Last = value;
    }

    public void Clear()
    {
        Array.Clear(_samples);
        _next = 0;
        _sum = 0;
        Count = 0;
        Last = 0;
    }
}
