using System;
using System.Collections.Generic;
using System.Linq;

namespace WaveSync.Wpf;

// Queue stabilization, not hardware clock measurement. Preserve an observed
// baseline instead of substituting a new user delay. All units explicit.
internal sealed record DriftDecision(int Ppm,string State);
internal sealed class DriftController
{
    internal const int Limit=250, Step=25;
    private readonly List<double> _samples=new();
    private QueueReading? _last;
    private long _windowStart;
    private double? _baseline;
    private int _ppm;
    internal DriftDecision Add(QueueReading r)
    {
        var old=_last;
        _last=r;
        bool valid=r.Generation!=0&&r.Rate>=8000&&r.Rate<=384000&&r.Capacity>0&&
            r.Frames<r.Capacity&&r.Delay<=500&&r.Frames>=r.Rate/100&&
            r.Frames<=r.Capacity*0.90;
        bool changed=old!=null&&(r.Generation!=old.Generation||r.Rate!=old.Rate||
            r.Capacity!=old.Capacity||r.Delay!=old.Delay||r.Underruns!=old.Underruns||
            r.Overruns!=old.Overruns||r.Tick<=old.Tick||r.Tick-old.Tick>2500);
        if(!valid||changed)
        {
            _samples.Clear();_baseline=null;_ppm=0;_windowStart=r.Tick;
            return new(0,"Re-observing");
        }
        if(_samples.Count==0)_windowStart=r.Tick;
        _samples.Add(1000.0*r.Frames/r.Rate);
        long required=_baseline==null?10000:5000;
        if(r.Tick-_windowStart<required||_samples.Count<8)
            return new(_ppm,_baseline==null?"Learning baseline":"Stabilizing queue");
        var average=_samples.Average();
        _samples.Clear();
        if(_baseline==null){_baseline=average;return new(0,"Baseline ready");}
        var error=average-_baseline.Value;
        // Small dead band; proportional command with bounded slew. A growing
        // queue needs faster consumption, not a larger playback delay.
        int target=Math.Abs(error)<=5?0:(int)Math.Clamp(Math.Round(error*10),-Limit,Limit);
        _ppm=Math.Clamp(target,_ppm-Step,_ppm+Step);
        return new(_ppm,"Stabilizing queue");
    }
}
