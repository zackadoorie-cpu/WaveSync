using System;
using System.Collections.Generic;
using System.Linq;

namespace WaveSync.Wpf;

internal sealed record TrialDelayState(string Id, string Name, double DelayMs);
internal sealed record TrialDelayChange(string Id, string Name, double Before, int After);
internal sealed record TrialDelayReceipt(string SourceId, TrialDelayChange[] Changes);

internal static class CalibrationTrial
{
    internal static TrialDelayReceipt Prepare(string sourceId, IReadOnlyList<TrialDelayState> current, IReadOnlyList<DelayPreviewRow> rows)
    {
        if (string.IsNullOrWhiteSpace(sourceId) || current.Count < 2 || current.Count > 16 || rows.Count != current.Count ||
            current.Any(d => string.IsNullOrWhiteSpace(d.Id) || !double.IsFinite(d.DelayMs) || d.DelayMs < 0 || d.DelayMs > 500) ||
            current.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != current.Count ||
            rows.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != rows.Count ||
            rows.Any(d => d.Direct || d.ExtraDelayMs < 0 || d.ExtraDelayMs > 500))
            throw new InvalidOperationException("Invalid managed delay trial.");
        var byId = current.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
        var changes = rows.Select(row =>
        {
            if (!byId.TryGetValue(row.Id, out var old)) throw new InvalidOperationException("Participating speakers changed.");
            return new TrialDelayChange(old.Id,old.Name,old.DelayMs,row.ExtraDelayMs);
        }).ToArray();
        return new(sourceId,changes);
    }

    // Refuse stale previews and undo that would overwrite any subsequent edit.
    internal static bool Matches(TrialDelayReceipt receipt,string sourceId,IReadOnlyList<TrialDelayState> current,bool applied)
    {
        if (!string.Equals(receipt.SourceId,sourceId,StringComparison.OrdinalIgnoreCase) ||
            current.Count != receipt.Changes.Length ||
            current.Select(d=>d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=current.Count) return false;
        var byId=current.ToDictionary(d=>d.Id,StringComparer.OrdinalIgnoreCase);
        return receipt.Changes.All(change=>byId.TryGetValue(change.Id,out var state) &&
            double.IsFinite(state.DelayMs) && Math.Abs(state.DelayMs-(applied?change.After:change.Before))<.001);
    }
}
