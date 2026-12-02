using System;
using System.Collections.Generic;
using System.Linq;

namespace WaveSync.Wpf;

internal sealed record QueueReading(long Tick, ulong Generation, uint Rate, uint Frames, uint Capacity, uint Delay, ulong Underruns, ulong Overruns);
internal sealed record QueueReport(double QueueMs, double? ChangeMs, string State);

internal sealed class QueueTrend
{
    private readonly List<QueueReading> _history = new();
    internal QueueReport? Add(QueueReading value)
    {
        if(value.Rate==0||value.Capacity==0||value.Frames>=value.Capacity||value.Generation==0)
        { _history.Clear(); return null; }
        if(_history.Count>0)
        {
            var previous=_history[^1];
            if(value.Generation!=previous.Generation||value.Rate!=previous.Rate||value.Delay!=previous.Delay||
               value.Capacity!=previous.Capacity||value.Underruns!=previous.Underruns||value.Overruns!=previous.Overruns||
               value.Tick<=previous.Tick||value.Tick-previous.Tick>2500)
                _history.Clear();
        }
        _history.Add(value);
        while(_history.Count>61||value.Tick-_history[0].Tick>31000) _history.RemoveAt(0);
        double ms(QueueReading r)=>1000.0*r.Frames/r.Rate;
        if(_history.Count<20||value.Tick-_history[0].Tick<29000)
            return new(ms(value),null,"observing");
        var change=_history.TakeLast(5).Average(ms)-_history.Take(5).Average(ms);
        return new(ms(value),change,Math.Abs(change)<10?"roughly steady":change>0?"queue growing":"queue shrinking");
    }
}
