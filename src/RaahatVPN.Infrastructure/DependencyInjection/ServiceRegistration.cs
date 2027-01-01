using Microsoft.Extensions.DependencyInjection;
using RaahatVPN.Application.Abstractions;
using RaahatVPN.Application.Events;
using RaahatVPN.Application.Orchestration;
using RaahatVPN.Infrastructure.Diagnostics;
using RaahatVPN.Infrastructure.Logging;
using RaahatVPN.Infrastructure.Monitoring;
using RaahatVPN.Infrastructure.Security;
using RaahatVPN.Infrastructure.Storage;
using RaahatVPN.Infrastructure.Windows;
using RaahatVPN.Services;
namespace RaahatVPN.Infrastructure.DependencyInjection;
public static class ServiceRegistration
{
    public static IServiceCollection AddRaahatInfrastructure(this IServiceCollection s)
    {
        s.AddSingleton<IAppPaths,AppPaths>();s.AddSingleton<IAppLogger,RotatingFileLogger>();
        s.AddSingleton<ISettingsRepository,JsonSettingsRepository>();s.AddSingleton<ISecretStore,DpapiSecretStore>();
        s.AddSingleton<ISingleInstanceGuard,SingleInstanceGuard>();s.AddSingleton<IWindowsSecurityContext,WindowsSecurityContext>();
        s.AddSingleton<IWindowsPowerStatus,WindowsPowerStatusService>();s.AddSingleton<IResourceMonitor,ProcessResourceMonitor>();
        s.AddSingleton<IEventBus,EventBus>();s.AddSingleton<IOperationCoordinator,OperationCoordinator>();
        s.AddSingleton<ISubscriptionService,SubscriptionService>();s.AddSingleton<IVpnEngine,SingBoxService>();
        s.AddSingleton<IUpdateService,UpdateService>();s.AddSingleton<IDiagnosticsExporter,DiagnosticsService>();
        return s;
    }
}