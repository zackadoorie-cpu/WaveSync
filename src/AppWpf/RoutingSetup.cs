using System;
using System.Collections.Generic;
using System.Linq;

namespace WaveSync.Wpf;

internal sealed record RoutingEndpoint(string Id, string Name, bool IsDefault, bool Selected);
internal enum RoutingStage { NoDefault, CableUnavailable, SelectCable, ManagedReady }
internal sealed record RoutingSnapshot(RoutingStage Stage, string DefaultName, int CableCount, int SpeakerCount, int SelectedCount)
{
    public string Status => Stage switch
    {
        RoutingStage.NoDefault => "No active Windows default output",
        RoutingStage.CableUnavailable => "Direct mode · VB-CABLE not detected",
        RoutingStage.SelectCable => "Direct mode · VB-CABLE available",
        _ => "Managed source selected"
    };
}

internal static class RoutingSetup
{
    public static bool IsCableInput(string name) =>
        name.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase) &&
        name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase);

    public static RoutingSnapshot Inspect(IEnumerable<RoutingEndpoint> endpoints)
    {
        var list = endpoints.ToArray();
        var defaults = list.Where(d => d.IsDefault).ToArray();
        var cables = list.Count(d => IsCableInput(d.Name));
        var speakers = list.Where(d => !IsCableInput(d.Name)).ToArray();
        var source = defaults.Length == 1 ? defaults[0] : null;
        var stage = source == null ? RoutingStage.NoDefault :
            IsCableInput(source.Name) ? RoutingStage.ManagedReady :
            cables == 0 ? RoutingStage.CableUnavailable : RoutingStage.SelectCable;
        return new(stage, source?.Name ?? "None", cables, speakers.Length,
            speakers.Count(d => d.Selected && !d.IsDefault));
    }
}
