using System;
using System.Threading;

namespace WaveSync.Wpf;

// Only a wake-up signal, no commands or external input. Session-local like the mutex.
internal sealed class InstanceActivation : IDisposable
{
    internal const string EventName = @"Local\WaveSyncEnhanced-Activate";
    private readonly EventWaitHandle _event;
    private readonly RegisteredWaitHandle _wait;
    private int _disposed;

    internal InstanceActivation(string name, Action activate)
    {
        _event = new EventWaitHandle(false, EventResetMode.AutoReset, name);
        try
        {
            _wait = ThreadPool.RegisterWaitForSingleObject(_event, (_, _) =>
            {
                if (Volatile.Read(ref _disposed) == 0) activate();
            }, null, Timeout.Infinite, false);
        }
        catch { _event.Dispose(); throw; }
    }

    internal static bool TrySignal(string name)
    {
        // A second launch can arrive while the first is constructing its window.
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                using var signal = EventWaitHandle.OpenExisting(name);
                return signal.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { Thread.Sleep(50); }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.IO.IOException) { return false; }
        }
        return false;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        using var finished = new ManualResetEvent(false);
        if (_wait.Unregister(finished)) finished.WaitOne();
        _event.Dispose();
    }
}
