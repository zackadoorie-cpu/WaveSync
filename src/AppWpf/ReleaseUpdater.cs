using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace WaveSync.Wpf;

internal sealed record UpdateRelease(string Tag, string Version, string ZipName, string HashName, bool UseIpv4 = false);
internal static class ReleaseUpdater
{
    private const string Repo = "zackadoorie-cpu/WaveSync";
    private const long MaxZip = 250L * 1024 * 1024;
    private const long MaxExtract = 1024L * 1024 * 1024;
    internal const string ReleasesPage = "https://github.com/" + Repo + "/releases";
    private static readonly HttpClient Http=CreateClient(false);
    private static readonly HttpClient Ipv4=CreateClient(true);
    private static HttpClient CreateClient(bool ipv4)
    {
        var handler=new SocketsHttpHandler
        {
            ConnectTimeout=TimeSpan.FromSeconds(8),
            PooledConnectionLifetime=TimeSpan.FromMinutes(2)
        };
        // Keep Windows proxy policy and normal HTTPS certificate validation.
        // Only the socket address family is changed for this fallback.
        if(ipv4)handler.ConnectCallback=async(context,token)=>
        {
            var addresses=await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host,AddressFamily.InterNetwork,token).ConfigureAwait(false);
            Exception? last=null;
            foreach(var address in addresses)
            {
                var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp){NoDelay=true};
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address,context.DnsEndPoint.Port),token).ConfigureAwait(false);
                    return new NetworkStream(socket,ownsSocket:true);
                }
                catch(SocketException ex){socket.Dispose();last=ex;}
                catch{socket.Dispose();throw;}
            }
            throw new HttpRequestException("No reachable IPv4 address.",last);
        };
        var client=new HttpClient(handler){Timeout=Timeout.InfiniteTimeSpan};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WaveSyncEnhanced-Updater/1.0");
        return client;
    }

    // Retrying only idempotent small requests avoids repeating an entire
    // package transfer or retrying a forbidden/rate-limited API response.
    internal static async Task<string> ReadSmallAsync(HttpClient client,string url,int limit,
        TimeSpan attemptTimeout,TimeSpan retryDelay,CancellationToken cancellation=default)
    {
        if(limit<=0)throw new ArgumentOutOfRangeException(nameof(limit));
        for(int attempt=0;;attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(attemptTimeout);
            try
            {
                using var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                if(response.Content.Headers.ContentLength>limit)throw new InvalidDataException("Update response too large.");
                await using var stream=await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                using var output=new MemoryStream();
                var buffer=new byte[8192];
                int n;
                while((n=await stream.ReadAsync(buffer.AsMemory(),deadline.Token).ConfigureAwait(false))!=0)
                {
                    if(output.Length+n>limit)throw new InvalidDataException("Update response too large.");
                    output.Write(buffer,0,n);
                }
                return System.Text.Encoding.UTF8.GetString(output.ToArray());
            }
            catch(Exception ex) when(attempt<2&&!cancellation.IsCancellationRequested&&IsTransient(ex))
            {
                await Task.Delay(retryDelay*(attempt+1),cancellation).ConfigureAwait(false);
            }
        }
    }
    internal static bool IsTransient(Exception ex) =>
        ex is OperationCanceledException || ex is IOException && ex is not InvalidDataException ||
        ex is HttpRequestException http && (http.StatusCode==null||http.StatusCode==HttpStatusCode.RequestTimeout||
            (int)http.StatusCode.Value>=500);
    internal static string Explain(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } =>
            "GitHub refused or rate-limited the request. Try again later or use your browser.",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "The release or asset was not found.",
        OperationCanceledException => "The GitHub request timed out or was cancelled.",
        HttpRequestException => "Could not reach GitHub or its download server.",
        _ => "The update could not be completed."
    };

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
        var url=$"https://api.github.com/repos/{Repo}/releases?per_page=50";
        var (content,ipv4)=await ReadWithFallbackAsync(Http,Ipv4,url,4*1024*1024,TimeSpan.FromSeconds(12)).ConfigureAwait(false);
        var found=SelectRelease(content,CurrentVersion);
        return found==null?null:found with { UseIpv4=ipv4 };
    }

    internal static async Task<(string Content,bool Ipv4)> ReadWithFallbackAsync(HttpClient primary,HttpClient alternate,string url,int max,TimeSpan timeout)
    {
        try
        {
            // First use the normal OS route. Do not retry policy/HTTP
            // authorization or data-integrity errors on another transport.
            using var deadline=new CancellationTokenSource(timeout);
            return (await ReadSmallAsync(primary,url,max,timeout,TimeSpan.Zero,deadline.Token).ConfigureAwait(false),false);
        }
        catch(Exception ex) when(IsTransient(ex))
        {
            return (await ReadSmallAsync(alternate,url,max,timeout,TimeSpan.FromMilliseconds(500)).ConfigureAwait(false),true);
        }
    }

    internal static UpdateRelease? SelectRelease(string content,string currentVersion)
    {
        using var json = JsonDocument.Parse(content);
        UpdateRelease? best = null;
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean()) continue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            if (!tag.StartsWith("v", StringComparison.Ordinal) || ParseVersion(tag) is null || Compare(tag, currentVersion) <= 0) continue;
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
            var client=release.UseIpv4?Ipv4:Http;
            var hash = (await ReadSmallAsync(client,AssetUrl(release,release.HashName),1024,TimeSpan.FromSeconds(12),TimeSpan.FromMilliseconds(500)).ConfigureAwait(false)).Trim();
            using var transfer=new CancellationTokenSource(TimeSpan.FromMinutes(5));
            if (!Regex.IsMatch(hash, "^[A-Fa-f0-9]{64}$")) throw new InvalidDataException("Invalid release checksum.");
            using (var response = await client.GetAsync(AssetUrl(release, release.ZipName), HttpCompletionOption.ResponseHeadersRead, transfer.Token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MaxZip) throw new InvalidDataException("Update too large.");
                await using var input = await response.Content.ReadAsStreamAsync(transfer.Token).ConfigureAwait(false);
                await using var output = File.Create(zipPath);
                var buffer = new byte[65536];
                long count = 0;
                int n;
                while ((n = await input.ReadAsync(buffer.AsMemory(),transfer.Token).ConfigureAwait(false)) != 0)
                {
                    count += n;
                    if (count > MaxZip) throw new InvalidDataException("Update too large.");
                    await output.WriteAsync(buffer.AsMemory(0, n),transfer.Token).ConfigureAwait(false);
                }
            }
            return await VerifyExtractAsync(zipPath,install,hash).ConfigureAwait(false);
        }
        catch
        {
            try { Directory.Delete(stage, true); } catch { }
            throw;
        }
    }

    private static async Task<string> VerifyExtractAsync(string zipPath,string install,string hash)
    {
        if(!Regex.IsMatch(hash,"^[A-Fa-f0-9]{64}$"))throw new InvalidDataException("Invalid package checksum.");
        await using(var stream=File.OpenRead(zipPath))
        {
            var actual=Convert.ToHexString(await SHA256.HashDataAsync(stream).ConfigureAwait(false));
            if(!string.Equals(actual,hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Update checksum mismatch.");
        }
        using(var archive=ZipFile.OpenRead(zipPath))
        {
            if(archive.Entries.Count>3000||archive.Entries.Sum(e=>e.Length)>MaxExtract)throw new InvalidDataException("Update archive too large.");
            archive.ExtractToDirectory(install);
        }
        var exe=Path.Combine(install,"WaveSyncEnhanced.exe");
        if(!File.Exists(exe)||!File.Exists(Path.Combine(install,"WaveSyncEngine.dll")))throw new InvalidDataException("Incomplete update.");
        File.Delete(zipPath);
        return exe;
    }

    internal static string LocalVersion(string path,string current)
    {
        var match=Regex.Match(Path.GetFileName(path),@"^WaveSyncEnhanced-(\d{1,5}\.\d{1,5}\.\d{1,5}(?:-preview\.\d{1,8})?)-win-x64\.zip$",RegexOptions.CultureInvariant);
        if(!match.Success||ParseVersion(match.Groups[1].Value)==null||Compare(match.Groups[1].Value,current)<=0)
            throw new InvalidDataException("Choose a newer official WaveSync Windows x64 ZIP.");
        return match.Groups[1].Value;
    }

    public static Task<string> InstallLocalAsync(string path,string checksum)=>StageLocalAsync(path,checksum,CurrentVersion,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WaveSyncEnhanced","versions"));

    internal static async Task<string> StageLocalAsync(string path,string checksum,string current,string root)
    {
        var version=LocalVersion(path,current);
        checksum=checksum.Trim();
        if(!Regex.IsMatch(checksum,"^[A-Fa-f0-9]{64}$"))throw new InvalidDataException("Invalid package checksum.");
        if(new FileInfo(path).Length is <=0 or >MaxZip)throw new InvalidDataException("Invalid package size.");
        Directory.CreateDirectory(root);
        var stage=Path.Combine(root,version+"-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            var zipPath=Path.Combine(stage,"package.zip");
            await using(var source=File.OpenRead(path))
            await using(var target=File.Create(zipPath))
            {
                var buffer=new byte[65536];long total=0;int n;
                while((n=await source.ReadAsync(buffer.AsMemory()).ConfigureAwait(false))!=0)
                {
                    total+=n;
                    if(total>MaxZip)throw new InvalidDataException("Update too large.");
                    await target.WriteAsync(buffer.AsMemory(0,n)).ConfigureAwait(false);
                }
            }
            return await VerifyExtractAsync(zipPath,Path.Combine(stage,"app"),checksum).ConfigureAwait(false);
        }
        catch
        {
            try{Directory.Delete(stage,true);}catch{}
            throw;
        }
    }
}
