using System;
using System.Collections.Generic;
using System.Linq;

namespace WaveSync.Wpf;

internal static class TrayProfiles
{
    internal static string[] Names(IEnumerable<SpeakerProfile> profiles) =>
        profiles.Select(p=>p.Name).OrderBy(n=>n,StringComparer.OrdinalIgnoreCase).ToArray();
    internal static string MenuLabel(string name) => name.Replace("&","&&");
    internal static SpeakerProfile Find(IEnumerable<SpeakerProfile> profiles,string name) =>
        profiles.SingleOrDefault(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException("Saved profile no longer exists. Reopen the profile menu.");
}
