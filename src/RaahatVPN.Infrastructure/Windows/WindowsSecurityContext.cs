using System.Security.Principal;
using RaahatVPN.Application.Abstractions;
namespace RaahatVPN.Infrastructure.Windows;
public sealed class WindowsSecurityContext:IWindowsSecurityContext
{
    public bool IsElevated
    {
        get{if(!OperatingSystem.IsWindows())return false;using var identity=WindowsIdentity.GetCurrent();return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);}
    }
}