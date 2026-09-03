using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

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
    private static extern bool SetDllDirectory(string lpPathName);

    static AudioEngineNative()
    {
        EnsureNativeLibrary();
    }

    private static void EnsureNativeLibrary()
    {
        try
        {
            string localDll = Path.Combine(AppContext.BaseDirectory, "WaveSyncEngine.dll");
            if (File.Exists(localDll))
            {
                return;
            }

            string targetDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaveSync");
            Directory.CreateDirectory(targetDir);
            string targetPath = Path.Combine(targetDir, "WaveSyncEngine.dll");

            var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            var resourceNames = assembly.GetManifestResourceNames();
            string? match = resourceNames.FirstOrDefault(n => n.EndsWith("WaveSyncEngine.dll", StringComparison.OrdinalIgnoreCase));
            
            if (match != null)
            {
                using var stream = assembly.GetManifestResourceStream(match);
                if (stream != null)
                {
                    using var fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                    stream.CopyTo(fs);
                }
            }

            if (File.Exists(targetPath))
            {
                SetDllDirectory(targetDir);
            }
        }
        catch { }
    }

    // ── Lifecycle ──────────────────────────────────────────

    [DllImport(DllName, EntryPoint = "wavesync_engine_create", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int EngineCreate(out nint engine);

    [DllImport(DllName, EntryPoint = "wavesync_engine_destroy", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void EngineDestroy(nint engine);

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

    [DllImport(DllName, EntryPoint = "wavesync_add_output", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int AddOutput(nint engine, string deviceId);

    [DllImport(DllName, EntryPoint = "wavesync_remove_output", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int RemoveOutput(nint engine, string deviceId);

    // ── Per-Device Controls ────────────────────────────────

    [DllImport(DllName, EntryPoint = "wavesync_set_volume", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int SetVolume(nint engine, string deviceId, float volume);

    [DllImport(DllName, EntryPoint = "wavesync_set_device_delay", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int SetDelay(nint engine, string deviceId, uint delayMs);

    [DllImport(DllName, EntryPoint = "wavesync_get_device_delay", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int GetDelay(nint engine, string deviceId, out uint delayMs);

    // ── Status ─────────────────────────────────────────────

    [DllImport(DllName, EntryPoint = "wavesync_get_status", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int GetStatus(nint engine, out NativeEngineStatus status);

    // ── Device Notifications ────────────────────────────────

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void NativeDeviceEventCallback(
        [MarshalAs(UnmanagedType.LPStr)] string deviceId,
        int eventType
    );

    [DllImport(DllName, EntryPoint = "wavesync_set_device_event_callback", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SetDeviceEventCallback(
        nint engine,
        NativeDeviceEventCallback? callback
    );
}
