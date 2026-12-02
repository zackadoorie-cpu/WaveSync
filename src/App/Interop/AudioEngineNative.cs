using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WaveSync.Interop;

/// <summary>
/// P/Invoke declarations for WaveSyncEngine.dll.
/// Maps 1:1 to the C API in wavesync_engine.h.
///
/// IMPORTANT: ViewModels must NOT call these directly.
/// Use IAudioEngineService instead.
/// </summary>
internal static class AudioEngineNative
{
    private const string DllName = "WaveSyncEngine";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hFile, uint dwFlags);

    private const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x00000008;

    private static readonly object LoadLock = new();
    private static IntPtr _nativeModule = IntPtr.Zero;

    static AudioEngineNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(AudioEngineNative).Assembly, ResolveNativeLibrary);
        EnsureNativeLibrary();
    }

    private static IntPtr ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!libraryName.Equals(DllName, StringComparison.OrdinalIgnoreCase) &&
            !libraryName.Equals(DllName + ".dll", StringComparison.OrdinalIgnoreCase))
        {
            return IntPtr.Zero;
        }

        EnsureNativeLibrary();
        return _nativeModule;
    }

    private static void EnsureNativeLibrary()
    {
        lock (LoadLock)
        {
            if (_nativeModule != IntPtr.Zero)
            {
                return;
            }

            string? dllPath = ResolveEngineDllPath();
            if (dllPath == null || !File.Exists(dllPath))
            {
                return;
            }

            _nativeModule = LoadLibraryEx(dllPath, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH);
        }
    }

    /// <summary>
    /// Prefer the DLL next to the app (dev builds / installer). Never overwrite a
    /// side-by-side DLL with a stale embedded copy. Extract embedded only when missing.
    /// </summary>
    private static string? ResolveEngineDllPath()
    {
        string baseDir = AppContext.BaseDirectory;
        string localDll = Path.Combine(baseDir, "WaveSyncEngine.dll");

        // Side-by-side DLL wins — this is what build scripts / installer deploy.
        if (File.Exists(localDll))
        {
            return localDll;
        }

        byte[]? embedded = ReadEmbeddedDll();
        if (embedded == null)
        {
            return null;
        }

        if (TryWriteVerified(localDll, embedded))
        {
            return localDll;
        }

        string cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WaveSyncEnhanced",
            "native");
        Directory.CreateDirectory(cacheDir);
        string cacheDll = Path.Combine(cacheDir, "WaveSyncEngine.dll");
        if (TryWriteVerified(cacheDll, embedded))
        {
            return cacheDll;
        }

        return null;
    }

    private static byte[]? ReadEmbeddedDll()
    {
        try
        {
            var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            string? match = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("WaveSyncEngine.dll", StringComparison.OrdinalIgnoreCase));
            if (match == null) return null;

            using var stream = assembly.GetManifestResourceStream(match);
            if (stream == null) return null;

            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static bool TryWriteVerified(string targetPath, byte[] payload)
    {
        try
        {
            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string expectedHash = Convert.ToHexString(SHA256.HashData(payload));

            if (File.Exists(targetPath))
            {
                byte[] existing = File.ReadAllBytes(targetPath);
                string existingHash = Convert.ToHexString(SHA256.HashData(existing));
                if (existingHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            string tempPath = targetPath + ".tmp";
            File.WriteAllBytes(tempPath, payload);
            File.Copy(tempPath, targetPath, overwrite: true);
            File.Delete(tempPath);

            byte[] written = File.ReadAllBytes(targetPath);
            string writtenHash = Convert.ToHexString(SHA256.HashData(written));
            return writtenHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    // ── Lifecycle ──────────────────────────────────────────

    [DllImport(DllName, EntryPoint = "wavesync_engine_create", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int EngineCreate(out nint engine);

    [DllImport(DllName, EntryPoint = "wavesync_engine_destroy", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void EngineDestroy(nint engine);

    [DllImport(DllName, EntryPoint = "wavesync_set_managed_source", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetManagedSource(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string id);

    [DllImport(DllName, EntryPoint = "wavesync_engine_start", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int EngineStart(nint engine);

    [DllImport(DllName, EntryPoint = "wavesync_engine_stop", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int EngineStop(nint engine);

    // ── Device Management ──────────────────────────────────

    [DllImport(DllName, EntryPoint = "wavesync_get_devices", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int GetDevices(
        nint engine,
        [In, Out] NativeDeviceInfo[] devices,
        int capacity,
        out int count
    );

    [DllImport(DllName, EntryPoint = "wavesync_refresh_devices", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int RefreshDevices(nint engine);

    [DllImport(DllName, EntryPoint = "wavesync_add_output", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int AddOutput(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId);

    [DllImport(DllName, EntryPoint = "wavesync_remove_output", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int RemoveOutput(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId);

    // ── Per-Device Controls ────────────────────────────────

    [DllImport(DllName, EntryPoint = "wavesync_set_volume", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetVolume(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId, float volume);

    [DllImport(DllName, EntryPoint = "wavesync_set_device_dialogue", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetDialogue(nint engine,[MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId,int enabled);
    [DllImport(DllName, EntryPoint = "wavesync_set_device_leveling", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetLeveling(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId, int enabled);

    [DllImport(DllName, EntryPoint = "wavesync_set_device_dynamics", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetDynamics(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId, uint mode);

    [DllImport(DllName, EntryPoint = "wavesync_set_device_eq", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetEq(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId, int bass, int mid, int treble, int enabled);

    [DllImport(DllName, EntryPoint = "wavesync_set_device_filter", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetFilter(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId, uint cutoffHz, int protect);

    [DllImport(DllName, EntryPoint = "wavesync_set_device_delay", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetDelay(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId, uint delayMs);

    [DllImport(DllName, EntryPoint = "wavesync_get_device_delay", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int GetDelay(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId, out uint delayMs);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MicInfo
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)] public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MicReport
    {
        public uint SampleRate, Channels;
        public ulong Frames;
        public double Rms, Peak;
        public ulong Clipped;
        public uint Invalid, TimestampErrors, Discontinuities;
    }

    [DllImport(DllName, EntryPoint = "wavesync_list_microphones", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ListMicrophones([In, Out] MicInfo[] items, int capacity, out int count);

    [DllImport(DllName, EntryPoint = "wavesync_check_microphone", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    internal static extern int CheckMicrophone([MarshalAs(UnmanagedType.LPWStr)] string id, out MicReport report);

    [DllImport(DllName, EntryPoint = "wavesync_test_speaker", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    internal static extern int TestSpeaker([MarshalAs(UnmanagedType.LPWStr)] string id);

    [StructLayout(LayoutKind.Sequential)]
    internal struct AcousticReport
    {
        public uint Accepted, LagSamples;
        public double Score, CompetingScore, StartBracketMs;
    }
    [DllImport(DllName, EntryPoint = "wavesync_measure_speaker", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    internal static extern int MeasureSpeaker([MarshalAs(UnmanagedType.LPWStr)] string speaker, [MarshalAs(UnmanagedType.LPWStr)] string microphone, out AcousticReport report);

    [DllImport(DllName, EntryPoint = "wavesync_measure_managed_path", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    internal static extern int MeasureManagedPath([MarshalAs(UnmanagedType.LPWStr)] string source, [MarshalAs(UnmanagedType.LPWStr)] string speaker, [MarshalAs(UnmanagedType.LPWStr)] string microphone, out AcousticReport report);

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeOutputHealth
    {
        public uint SampleRate, QueuedFrames, CapacityFrames, DelayMs;
        public ulong Generation, Underruns, Overruns;
    }
    [DllImport(DllName, EntryPoint = "wavesync_get_output_health", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int GetOutputHealth(nint engine,[MarshalAs(UnmanagedType.LPUTF8Str)] string id,out NativeOutputHealth health);

    [DllImport(DllName, EntryPoint = "wavesync_configure_drift", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ConfigureDrift(nint engine,int enabled);
    [DllImport(DllName, EntryPoint = "wavesync_set_output_rate_ppm", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetOutputRatePpm(nint engine,[MarshalAs(UnmanagedType.LPUTF8Str)] string id,ulong generation,uint delay,ulong underruns,ulong overruns,int ppm);

    // ── Status ─────────────────────────────────────────────

    [DllImport(DllName, EntryPoint = "wavesync_get_status", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int GetStatus(nint engine, out NativeEngineStatus status);

    // ── Device Notifications ────────────────────────────────

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void NativeDeviceEventCallback(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string deviceId,
        int eventType
    );

    [DllImport(DllName, EntryPoint = "wavesync_set_device_event_callback", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetDeviceEventCallback(
        nint engine,
        NativeDeviceEventCallback? callback
    );
}
