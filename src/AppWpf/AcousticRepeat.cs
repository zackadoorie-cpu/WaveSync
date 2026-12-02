using System;
using System.Collections.Generic;
using System.Linq;

namespace WaveSync.Wpf;

internal sealed record AcousticTrial(uint Samples, double Score, double Competing, double StartBracketMs);
internal sealed record AcousticSummary(double MedianMs, double SpreadMs, double WorstCorrelation, double WorstStartBracketMs);

internal static class AcousticRepeat
{
    internal const int TrialCount = 3;
    internal static AcousticSummary? Summarize(IReadOnlyList<AcousticTrial> trials)
    {
        if (trials.Count != TrialCount || trials.Any(t =>
            t.Samples > 16000 || !double.IsFinite(t.Score) || !double.IsFinite(t.Competing) ||
            !double.IsFinite(t.StartBracketMs) || t.Score < .60 || t.Score > 1 ||
            t.Competing < 0 || t.Competing > 1 || t.Score - t.Competing < .10 ||
            t.StartBracketMs < 0 || t.StartBracketMs > 10))
            return null;
        var sorted = trials.Select(t => t.Samples).OrderBy(v => v).ToArray();
        var spread = sorted[2] - sorted[0];
        if (spread > 96) return null;
        return new(sorted[1] / 8.0, spread / 8.0, trials.Min(t => t.Score), trials.Max(t => t.StartBracketMs));
    }
}
