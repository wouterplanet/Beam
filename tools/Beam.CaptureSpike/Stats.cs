using System.Diagnostics;

namespace Beam.CaptureSpike;

/// <summary>Accumulates named phase durations per trial (phases hit several times in one trial are summed).</summary>
internal sealed class PhaseTimer
{
    private readonly List<string> _order = [];
    private readonly Dictionary<string, List<double>> _samples = [];
    private readonly Dictionary<string, double> _current = [];
    private long _last;

    public IReadOnlyList<string> Order => _order;

    public IReadOnlyDictionary<string, List<double>> Samples => _samples;

    public void Begin() => _last = Stopwatch.GetTimestamp();

    public void Mark(string phase)
    {
        var now = Stopwatch.GetTimestamp();
        var ms = Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds;
        _last = now;
        if (!_samples.ContainsKey(phase))
        {
            _order.Add(phase);
            _samples[phase] = [];
        }

        _current[phase] = _current.GetValueOrDefault(phase) + ms;
    }

    public void CommitTrial()
    {
        foreach (var (phase, ms) in _current)
        {
            _samples[phase].Add(ms);
        }

        _current.Clear();
    }

    public void DiscardTrial() => _current.Clear();
}

internal sealed record Summary(int Count, double Min, double Median, double P95, double Max, double Mean)
{
    public static Summary? From(IReadOnlyCollection<double> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        var sorted = values.Order().ToArray();
        return new Summary(
            sorted.Length,
            sorted[0],
            Percentile(sorted, 0.50),
            Percentile(sorted, 0.95),
            sorted[^1],
            sorted.Average());
    }

    /// <summary>Linear interpolation between closest ranks (same definition as Excel PERCENTILE.INC).</summary>
    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 1)
        {
            return sorted[0];
        }

        var rank = p * (sorted.Length - 1);
        var lo = (int)Math.Floor(rank);
        var hi = Math.Min(lo + 1, sorted.Length - 1);
        return sorted[lo] + ((sorted[hi] - sorted[lo]) * (rank - lo));
    }
}
