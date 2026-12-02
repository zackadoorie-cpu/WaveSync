using System;
using System.Collections.Generic;
using System.Linq;

namespace WaveSync.Wpf;

internal sealed record DelayPreviewInput(string Id, string Name, bool Direct, double ArrivalMs);
internal sealed record DelayPreviewRow(string Id, string Name, bool Direct, double ArrivalMs, int ExtraDelayMs);
internal sealed record DelayPreviewResult(DelayPreviewRow[] Rows, string? Error);

internal static class DelayPreview
{
    internal static DelayPreviewResult Build(IReadOnlyList<DelayPreviewInput> inputs)
    {
        static DelayPreviewResult Fail(string message) => new([], message);
        if (inputs.Count < 2 || inputs.Count > 16)
            return Fail("Measure between two and sixteen participating speakers.");
        if (inputs.Any(d => string.IsNullOrWhiteSpace(d.Id) || !double.IsFinite(d.ArrivalMs) || d.ArrivalMs < 0 || d.ArrivalMs > 2000)
            || inputs.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != inputs.Count
            || inputs.Count(d => d.Direct) > 1)
            return Fail("Invalid or ambiguous measurement set.");
        var latest = inputs.Max(d => d.ArrivalMs);
        if (inputs.Any(d => d.Direct && latest - d.ArrivalMs > 2))
            return Fail("The direct Windows speaker would need extra delay. Enable full speaker control and repeat the measurements.");
        if (inputs.Any(d => latest - d.ArrivalMs > 500))
            return Fail("The estimated offset exceeds the 500 ms engine limit. No suggestion generated.");
        return new(inputs.Select(d => new DelayPreviewRow(d.Id, d.Name, d.Direct, d.ArrivalMs,
            d.Direct ? 0 : (int)Math.Round(latest - d.ArrivalMs, MidpointRounding.AwayFromZero)))
            .OrderByDescending(d => d.ArrivalMs).ToArray(), null);
    }
}
