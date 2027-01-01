using System.Diagnostics;
using System.Runtime.InteropServices;
using RaahatVPN.Application.Abstractions;
namespace RaahatVPN.Infrastructure.Windows;
public sealed class SingleInstanceGuard:ISingleInstanceGuard
{
    private Mutex? _mutex;private bool _owns;
    public bool TryAcquire()
    {
        if(_mutex is not null)return _owns;
        _mutex=new Mutex(true,@"Local\RaahatVPN.SingleInstance.v1",out var created);_owns=created;
        if(!created){_mutex.Dispose();_mutex=null;ActivateExisting();}
        return _owns;
    }
    private static void ActivateExisting()
    {
        var name=Path.GetFileNameWithoutExtension(Environment.ProcessPath)??"RaahatVPN";
        foreach(var p in Process.GetProcessesByName(name))
        {using(p){if(p.Id==Environment.ProcessId||p.MainWindowHandle==IntPtr.Zero)continue;ShowWindow(p.MainWindowHandle,9);SetForegroundWindow(p.MainWindowHandle);break;}}
    }
    public void Dispose(){if(_mutex is null)return;try{if(_owns)_mutex.ReleaseMutex();}catch(ApplicationException){} _mutex.Dispose();_mutex=null;_owns=false;}
    [DllImport("user32.dll")]private static extern bool ShowWindow(IntPtr handle,int command);
    [DllImport("user32.dll")]private static extern bool SetForegroundWindow(IntPtr handle);
}