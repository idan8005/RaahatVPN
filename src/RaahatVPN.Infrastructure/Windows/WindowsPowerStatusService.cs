using System.Runtime.InteropServices;
using RaahatVPN.Application.Abstractions;
namespace RaahatVPN.Infrastructure.Windows;
public sealed class WindowsPowerStatusService:IWindowsPowerStatus
{
    public bool IsOnBattery=>TryRead(out var s)&&s.ACLineStatus==0;
    public bool IsPowerSaving=>TryRead(out var s)&&s.SystemStatusFlag==1;
    private static bool TryRead(out PowerStatus s){s=default;return OperatingSystem.IsWindows()&&GetSystemPowerStatus(out s);}
    [StructLayout(LayoutKind.Sequential)]private struct PowerStatus{public byte ACLineStatus;public byte BatteryFlag;public byte BatteryLifePercent;public byte SystemStatusFlag;public int BatteryLifeTime;public int BatteryFullLifeTime;}
    [DllImport("kernel32.dll",SetLastError=true)]private static extern bool GetSystemPowerStatus(out PowerStatus systemPowerStatus);
}