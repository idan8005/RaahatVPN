using System.Diagnostics;
using RaahatVPN.Application.Abstractions;
namespace RaahatVPN.Infrastructure.Monitoring;
public sealed class ProcessResourceMonitor:IResourceMonitor
{
    private readonly IWindowsPowerStatus _power;private readonly Process _process=Process.GetCurrentProcess();private readonly object _sync=new();
    private TimeSpan _lastCpu;private long _lastAt;private bool _baseline;
    public ProcessResourceMonitor(IWindowsPowerStatus power)=>_power=power;
    public ResourceSnapshot Capture()
    {
        lock(_sync)
        {
            _process.Refresh();var now=Stopwatch.GetTimestamp();var cpu=_process.TotalProcessorTime;var percent=0d;
            if(_baseline){var elapsed=Stopwatch.GetElapsedTime(_lastAt,now);var delta=cpu-_lastCpu;if(elapsed.TotalMilliseconds>0)percent=Math.Clamp(delta.TotalMilliseconds/(elapsed.TotalMilliseconds*Environment.ProcessorCount)*100d,0d,100d);}
            _lastCpu=cpu;_lastAt=now;_baseline=true;TimeSpan uptime;try{uptime=DateTime.Now-_process.StartTime;}catch{uptime=TimeSpan.Zero;}
            return new ResourceSnapshot(DateTimeOffset.Now,percent,_process.WorkingSet64/1048576d,_process.HandleCount,_process.Threads.Count,uptime,_power.IsOnBattery,_power.IsPowerSaving);
        }
    }
}