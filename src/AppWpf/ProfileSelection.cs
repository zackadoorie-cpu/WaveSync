using System;
using System.Collections.Generic;
using System.Linq;

namespace WaveSync.Wpf;

internal static class ProfileSelection
{
    // Desired physical output selection is independent of Windows direct
    // playback and the virtual source checkbox. Unknown endpoints stay off
    // after loading a profile, including endpoints discovered later.
    internal static bool Requested(ProfileDevice? remembered, bool isDefault, bool virtualSource, bool profileLoaded, bool initialChoice)
        => !virtualSource && (remembered?.Selected ?? (!profileLoaded && (isDefault || initialChoice)));

    internal static bool DisplaySelected(bool requested, bool isDefault, bool virtualSource)
        => isDefault || (!virtualSource && requested);

    // A direct endpoint has system volume and no WaveSync delay. Do not
    // accidentally replace its remembered managed gain/delay or desired
    // selection merely because Windows currently plays it directly.
    internal static ProfileDevice Remember(ProfileDevice visible, ProfileDevice? remembered, bool direct, bool requested)
        => visible with {
            Selected = requested,
            Volume = direct && remembered != null ? remembered.Volume : visible.Volume,
            Delay = direct && remembered != null ? remembered.Delay : visible.Delay
        };

    internal static ProfileDevice[] Snapshot(IEnumerable<ProfileDevice> visible)
        => visible.Where(d => !RoutingSetup.IsCableInput(d.Name)).ToArray();

    internal static bool CanIncludeDirect(string shownId, string currentId, bool isDefault, bool virtualSource, bool requested)
        => !string.IsNullOrWhiteSpace(shownId) && string.Equals(shownId, currentId, StringComparison.OrdinalIgnoreCase)
           && DirectConflict(isDefault, virtualSource, requested);

    internal static bool DirectConflict(bool isDefault, bool virtualSource, bool requested)
        => isDefault && !virtualSource && !requested;
}
