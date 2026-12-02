using System;
using System.IO;
using System.Text.Json;
using System.Linq;

namespace WaveSync.Wpf;

internal sealed record RoutingRecoveryRecord(int Version, string Id, string Name);

internal sealed class RoutingRecoveryStore(string path)
{
    internal RoutingRecoveryRecord? Load()
    {
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 16384) throw new InvalidDataException("Routing recovery file is too large.");
        var record = JsonSerializer.Deserialize<RoutingRecoveryRecord>(File.ReadAllText(path));
        Validate(record);
        return record;
    }

    private static void Validate(RoutingRecoveryRecord? record)
    {
        if (record == null || record.Version != 1 || string.IsNullOrWhiteSpace(record.Id) ||
            record.Id.Length > 512 || record.Id.Any(char.IsControl) || string.IsNullOrWhiteSpace(record.Name) ||
            record.Name.Length > 512 || record.Name.Any(char.IsControl) || RoutingSetup.IsCableInput(record.Name))
            throw new InvalidDataException("Invalid physical playback recovery record.");
    }

    internal void Remember(RoutingEndpoint endpoint)
    {
        if (!endpoint.IsDefault) throw new InvalidOperationException("Only remember the current Windows default.");
        var record = new RoutingRecoveryRecord(1, endpoint.Id, endpoint.Name);
        Validate(record);
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(record));
            if (File.Exists(full)) File.Replace(temp, full, null);
            else File.Move(temp, full);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // Match only an active physical endpoint by exact ID, never friendly name.
    internal static RoutingEndpoint? Find(RoutingRecoveryRecord? record, RoutingEndpoint[] endpoints) =>
        record == null ? null : endpoints.FirstOrDefault(d =>
            string.Equals(d.Id, record.Id, StringComparison.OrdinalIgnoreCase) && !RoutingSetup.IsCableInput(d.Name));
}
