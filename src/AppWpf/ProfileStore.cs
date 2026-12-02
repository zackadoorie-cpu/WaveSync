using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace WaveSync.Wpf;

public sealed record ProfileDevice(string Id, string Name, bool Selected, double Volume, double Delay, int HighPassHz = 0, bool Protect = false, int BassDb = 0, int MidDb = 0, int TrebleDb = 0, bool EqEnabled = false, int DynamicsMode = 0, bool Leveling = false);
public sealed record SpeakerProfile(string Name, ProfileDevice[] Devices);
public sealed record ProfileDocument(int Version, SpeakerProfile[] Profiles);

public sealed class ProfileStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public IReadOnlyList<SpeakerProfile> Load()
    {
        if (!File.Exists(path)) return Array.Empty<SpeakerProfile>();
        var doc = JsonSerializer.Deserialize<ProfileDocument>(File.ReadAllText(path), Options);
        if (doc is null || doc.Version != 1 || doc.Profiles is null)
            throw new InvalidDataException("Unsupported profile file. Original file preserved.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in doc.Profiles)
        {
            Validate(p);
            if (!names.Add(p.Name)) throw new InvalidDataException("Duplicate profile names.");
        }
        return doc.Profiles;
    }

    public void Save(SpeakerProfile profile)
    {
        Validate(profile);
        var profiles = Load().Where(p => !string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        profiles.Add(profile);
        Write(profiles);
    }

    public void Delete(string name)
    {
        var profiles = Load().ToList();
        if (profiles.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) == 0)
            throw new InvalidOperationException("Profile not found.");
        Write(profiles);
    }

    private static void Validate(SpeakerProfile? profile)
    {
        if (profile is null || string.IsNullOrWhiteSpace(profile.Name) || profile.Name.Length > 80 || profile.Name != profile.Name.Trim() || profile.Devices is null)
            throw new InvalidDataException("Enter a profile name of 1–80 characters.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in profile.Devices)
        {
            if (d is null || string.IsNullOrWhiteSpace(d.Id) || d.Name is null || !ids.Add(d.Id) ||
                !double.IsFinite(d.Volume) || d.Volume < 0 || d.Volume > 100 ||
                !double.IsFinite(d.Delay) || d.Delay < 0 || d.Delay > 500 || d.HighPassHz < 0 || d.HighPassHz > 500 || d.BassDb is < -6 or > 6 || d.MidDb is < -6 or > 6 || d.TrebleDb is < -6 or > 6 || d.DynamicsMode is < 0 or > 2)
                throw new InvalidDataException("Invalid or duplicate device in profile.");
        }
    }

    private void Write(List<SpeakerProfile> profiles)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new ProfileDocument(1, profiles.ToArray()), Options));
            if (File.Exists(full)) File.Replace(temp, full, null);
            else File.Move(temp, full);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
