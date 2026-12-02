using System;
using System.Linq;

namespace WaveSync.Wpf;

internal static class DefaultRoutingTransaction
{
    private static bool Same(string? a,string? b) => string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    private static bool All(string[] ids,string id) => ids.Length == 3 && ids.All(x => Same(x,id));

    // Only switch a uniform set of playback roles. A split configuration is
    // intentionally left to Windows settings; never alter recording defaults.
    internal static void Switch(string expected,string target,Func<string[]> read,Action<string,int> set)
    {
        if(string.IsNullOrWhiteSpace(expected)||string.IsNullOrWhiteSpace(target)||Same(expected,target))
            throw new InvalidOperationException("Choose a different active playback endpoint.");
        if(!All(read(),expected))
            throw new InvalidOperationException("Windows playback defaults differ or have changed. Use Windows Sound settings instead.");
        try
        {
            for(int role=0;role<3;role++)
            {
                var current=read();
                if(current.Length!=3||current.Any(id=>!Same(id,expected)&&!Same(id,target)))
                    throw new InvalidOperationException("Windows playback defaults changed during switching.");
                if(!Same(current[role],target))set(target,role);
            }
            if(!All(read(),target))throw new InvalidOperationException("Windows did not confirm the new defaults.");
        }
        catch(Exception ex)
        {
            bool restored=false;
            try
            {
                var current=read();
                if(current.Length==3&&current.All(id=>Same(id,expected)||Same(id,target)))
                {
                    for(int role=0;role<3;role++)
                    {
                        current=read();
                        if(current.Length!=3||current.Any(id=>!Same(id,expected)&&!Same(id,target)))break;
                        if(Same(current[role],target))set(expected,role);
                    }
                    restored=All(read(),expected);
                }
            }
            catch { }
            throw new InvalidOperationException(restored
                ? "Switch failed; previous playback defaults restored. Use Windows Sound settings."
                : "Switch failed; previous defaults could not be verified. Open Windows Sound and select your usual speaker.",ex);
        }
    }
}
