using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace WaveSync.Wpf;

internal sealed record UpdateRelease(string Tag, string Version, string ZipName, string HashName);
internal static class ReleaseUpdater
{
    private const string Repo = "zackadoorie-cpu/WaveSync";
    private const long MaxZip = 250L * 1024 * 1024;
    private const long MaxExtract = 1024L * 1024 * 1024;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    static ReleaseUpdater() { Http.DefaultRequestHeaders.UserAgent.ParseAdd("WaveSyncEnhanced-Updater/1.0"); }

    public static string CurrentVersion => (Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    // Supported release channel: numeric stable versions and numbered previews only.
    internal static (Version Core, int Preview)? ParseVersion(string value)
    {
        var m = Regex.Match(value, @"^v?(\d{1,5}\.\d{1,5}\.\d{1,5})(?:-preview\.(\d{1,8}))?$");
        if (!m.Success || !Version.TryParse(m.Groups[1].Value, out var core)) return null;
        var preview = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : int.MaxValue;
        return (core, preview);
    }

    internal static int Compare(string a, string b)
    {
        var left = ParseVersion(a) ?? throw new FormatException("Invalid version.");
        var right = ParseVersion(b) ?? throw new FormatException("Invalid version.");
        int result = left.Core.CompareTo(right.Core);
        return result != 0 ? result : left.Preview.CompareTo(right.Preview);
    }

    public static async Task<UpdateRelease?> CheckAsync()
    {
        using var response = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases?per_page=50").ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        UpdateRelease? best = null;
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean()) continue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            if (!tag.StartsWith("v", StringComparison.Ordinal) || ParseVersion(tag) is null || Compare(tag, CurrentVersion) <= 0) continue;
            var version = tag[1..];
            var zip = $"WaveSyncEnhanced-{version}-win-x64.zip";
            var hash = zip + ".sha256";
            var assets = release.GetProperty("assets").EnumerateArray().ToArray();
            if (!assets.Any(a => a.GetProperty("name").GetString() == zip && a.GetProperty("size").GetInt64() is > 0 and <= MaxZip) ||
                !assets.Any(a => a.GetProperty("name").GetString() == hash && a.GetProperty("size").GetInt64() is > 0 and <= 1024)) continue;
            if (best == null || Compare(tag, best.Tag) > 0) best = new(tag, version, zip, hash);
        }
        return best;
    }

    private static string AssetUrl(UpdateRelease r, string name) => $"https://github.com/{Repo}/releases/download/{r.Tag}/{name}";

    public static async Task<string> DownloadAsync(UpdateRelease release)
    {
        // Fresh side-by-side folder; never overwrite the running or older version.
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaveSyncEnhanced", "versions");
        Directory.CreateDirectory(root);
        var stage = Path.Combine(root, release.Version + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var zipPath = Path.Combine(stage, "package.zip");
        var install = Path.Combine(stage, "app");
        try
        {
            var hash = (await Http.GetStringAsync(AssetUrl(release, release.HashName)).ConfigureAwait(false)).Trim();
            if (!Regex.IsMatch(hash, "^[A-Fa-f0-9]{64}$")) throw new InvalidDataException("Invalid release checksum.");
            using (var response = await Http.GetAsync(AssetUrl(release, release.ZipName), HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MaxZip) throw new InvalidDataException("Update too large.");
                await using var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using var output = File.Create(zipPath);
                var buffer = new byte[65536];
                long count = 0;
                int n;
                while ((n = await input.ReadAsync(buffer).ConfigureAwait(false)) != 0)
                {
                    count += n;
                    if (count > MaxZip) throw new InvalidDataException("Update too large.");
                    await output.WriteAsync(buffer.AsMemory(0, n)).ConfigureAwait(false);
                }
            }
            await using (var stream = File.OpenRead(zipPath))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream).ConfigureAwait(false));
                if (!string.Equals(actual, hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Update checksum mismatch.");
            }
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                if (archive.Entries.Count > 3000 || archive.Entries.Sum(e => e.Length) > MaxExtract) throw new InvalidDataException("Update archive too large.");
                archive.ExtractToDirectory(install);
            }
            var exe = Path.Combine(install, "WaveSyncEnhanced.exe");
            if (!File.Exists(exe) || !File.Exists(Path.Combine(install, "WaveSyncEngine.dll"))) throw new InvalidDataException("Incomplete update.");
            File.Delete(zipPath);
            return exe;
        }
        catch
        {
            try { Directory.Delete(stage, true); } catch { }
            throw;
        }
    }
}
