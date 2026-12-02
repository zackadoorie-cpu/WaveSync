using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Security.Cryptography;

namespace WaveSync.Wpf;

internal sealed record StartupProfilePreference(int Version,string ProfileName,bool AutoPlay,string? SourceId,string? Fingerprint);

internal sealed class StartupProfileStore(string path)
{
    internal static StartupProfileStore Local() => new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WaveSyncEnhanced","startup-profile.json"));
    internal StartupProfilePreference? Load()
    {
        if(!File.Exists(path))return null;
        if(new FileInfo(path).Length>16384)throw new InvalidDataException("Startup profile preference too large.");
        var p=JsonSerializer.Deserialize<StartupProfilePreference>(File.ReadAllText(path));
        Validate(p);
        return p;
    }
    private static void Validate(StartupProfilePreference? p)
    {
        if(p==null||p.Version!=1||string.IsNullOrWhiteSpace(p.ProfileName)||p.ProfileName.Length>80||
           p.ProfileName!=p.ProfileName.Trim()||
           (p.AutoPlay&&(string.IsNullOrWhiteSpace(p.SourceId)||p.SourceId.Length>512||p.SourceId.Any(char.IsControl)||
           p.Fingerprint==null||p.Fingerprint.Length!=64||p.Fingerprint.Any(c=>!Uri.IsHexDigit(c))))||
           (!p.AutoPlay&&(p.SourceId!=null||p.Fingerprint!=null)))
            throw new InvalidDataException("Invalid startup profile preference.");
    }
    internal void Save(StartupProfilePreference? p)
    {
        if(p==null){if(File.Exists(path))File.Delete(path);return;}
        Validate(p);
        var full=Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp=full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(p));
            if(File.Exists(full))File.Replace(temp,full,null);
            else File.Move(temp,full);
        }
        finally {if(File.Exists(temp))File.Delete(temp);}
    }
}
internal static class StartupProfilePolicy
{
    internal static string Fingerprint(SpeakerProfile profile) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(ProfileSelection.Snapshot(profile.Devices).OrderBy(d=>d.Id,StringComparer.OrdinalIgnoreCase).ToArray())));
    internal static string[] Requested(SpeakerProfile profile) => ProfileSelection.Snapshot(profile.Devices).Where(d=>d.Selected).Select(d=>d.Id).ToArray();
    internal static string? BlockReason(StartupProfilePreference p,SpeakerProfile profile,string? currentSource,bool virtualSource,IEnumerable<string> active)
    {
        if(!p.AutoPlay)return "Automatic streaming is disabled.";
        if(virtualSource)return "Managed routing requires manual start confirmation.";
        if(string.IsNullOrEmpty(currentSource)||!string.Equals(p.SourceId,currentSource,StringComparison.OrdinalIgnoreCase))
            return "Windows default speaker changed or is unavailable.";
        if(!string.Equals(p.ProfileName,profile.Name,StringComparison.OrdinalIgnoreCase)||!string.Equals(p.Fingerprint,Fingerprint(profile),StringComparison.Ordinal))
            return "Saved profile changed; review Startup settings to reauthorize streaming.";
        var ids=Requested(profile);
        if(ids.Length<2||!ids.Contains(currentSource,StringComparer.OrdinalIgnoreCase))
            return "Direct startup requires the default and at least one additional speaker selected.";
        if(!ids.All(new HashSet<string>(active,StringComparer.OrdinalIgnoreCase).Contains))
            return "A selected speaker is unavailable.";
        return null;
    }
}
