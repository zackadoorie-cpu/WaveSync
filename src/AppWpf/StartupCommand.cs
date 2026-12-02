using System;
using System.IO;

namespace WaveSync.Wpf;

internal static class StartupCommand
{
    internal static string Build(string exe,bool minimized)
    {
        if(string.IsNullOrWhiteSpace(exe)||exe.Contains('"')||exe.Contains('%')||exe.AnyControl()||
           !Path.IsPathFullyQualified(exe)||!string.Equals(Path.GetFileName(exe),"WaveSyncEnhanced.exe",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A full WaveSync executable path is required.");
        var command = "\"" + exe + "\" --startup" + (minimized ? " --minimized" : "");
        if(command.Length>260)throw new ArgumentException("Windows startup command is too long. Move WaveSync to a shorter folder path.");
        return command;
    }
    private static bool AnyControl(this string value)
    {
        foreach(char ch in value)if(char.IsControl(ch))return true;
        return false;
    }
    internal static bool TryRead(string? command,out string exe,out bool minimized)
    {
        exe="";minimized=false;
        if(string.IsNullOrEmpty(command)||command[0]!='"')return false;
        var end=command.IndexOf('"',1);
        if(end<2)return false;
        var path=command[1..end];
        var suffix=command[(end+1)..];
        if(suffix==" --startup --minimized")minimized=true;
        else if(suffix!=" --startup")return false;
        try { if(Build(path,minimized)!=command)return false; }
        catch(ArgumentException){return false;}
        exe=path;return true;
    }
    internal static string? Retarget(string? existing,string current,string next)
    {
        if(!TryRead(existing,out var exe,out var minimized)||
            !string.Equals(exe,current,StringComparison.OrdinalIgnoreCase))return null;
        return Build(next,minimized);
    }
}
