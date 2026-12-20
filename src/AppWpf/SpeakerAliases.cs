using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace WaveSync.Wpf;

internal sealed class SpeakerAliases(string path)
{
    internal Dictionary<string,string> Load()
    {
        if (!File.Exists(path)) return new(StringComparer.OrdinalIgnoreCase);
        if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("Speaker names file is too large.");
        var map = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Invalid speaker names file.");
        var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || !IsValid(pair.Value) || !result.TryAdd(pair.Key,pair.Value))
                throw new InvalidDataException("Invalid speaker name entry.");
        }
        return result;
    }

    internal static bool IsValid(string? name) => !string.IsNullOrWhiteSpace(name) &&
        name.Length <= 80 && name == name.Trim() && !name.Any(char.IsControl);

    internal void Save(string id, string? name)
    {
        if (string.IsNullOrWhiteSpace(id) || (name != null && !IsValid(name)))
            throw new InvalidDataException("Use a speaker name of 1–80 characters.");
        var map = Load();
        if (name == null) map.Remove(id);
        else map[id] = name;
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(map));
            if (File.Exists(full)) File.Replace(temp,full,null);
            else File.Move(temp,full);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
