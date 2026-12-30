using System;
using System.IO;
using Microsoft.Win32;

namespace WaveSync.Wpf;

internal static class WindowsStartup
{
    private const string KeyPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName="WaveSyncEnhanced";
    internal static string CurrentExe=>Environment.ProcessPath??throw new InvalidOperationException("Current executable path unavailable.");
    internal static string? Read()
    {
        using var key=Registry.CurrentUser.OpenSubKey(KeyPath);
        return key?.GetValue(ValueName,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }
    internal static void Configure(bool enabled,bool minimized)
    {
        using var key=Registry.CurrentUser.CreateSubKey(KeyPath,true)
            ??throw new InvalidOperationException("Windows startup registry unavailable.");
        if(enabled)
        {
            var exe=CurrentExe;
            if(!File.Exists(exe))throw new FileNotFoundException("WaveSync executable unavailable.",exe);
            key.SetValue(ValueName,StartupCommand.Build(exe,minimized),RegistryValueKind.String);
        }
        else key.DeleteValue(ValueName,false);
        var expected=enabled?StartupCommand.Build(CurrentExe,minimized):null;
        if(Read()!=expected)throw new InvalidOperationException("Could not verify the startup setting.");
    }
    internal static void RetargetAfterUpdate(string previousExe, string next)
    {
        var previous=Read();
        var replacement=StartupCommand.Retarget(previous,previousExe,next);
        if(replacement==null)return;
        if(!File.Exists(next))throw new FileNotFoundException("Updated executable unavailable.",next);
        using var key=Registry.CurrentUser.OpenSubKey(KeyPath,true)
            ??throw new InvalidOperationException("Windows startup registry unavailable.");
        if(!string.Equals(key.GetValue(ValueName,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string,previous,StringComparison.Ordinal))
            throw new InvalidOperationException("Startup setting changed during update.");
        key.SetValue(ValueName,replacement,RegistryValueKind.String);
        if(Read()!=replacement)throw new InvalidOperationException("Could not verify updated startup path.");
    }
}
