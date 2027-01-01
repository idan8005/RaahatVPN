using RaahatVPN.Models;
using RaahatVPN.Services;

namespace RaahatVPN.Application.Abstractions;
public interface ISubscriptionService { Task<ServerDirectoryResult> GetServersAsync(CancellationToken cancellationToken = default); }
public interface IVpnEngine : IAsyncDisposable
{
    bool IsRunning { get; }
    event Action<string>? LogReceived;
    event Action<bool>? ConnectionStateChanged;
    Task<string> EnsureRuntimeAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<VpnServer>> ValidateManyAsync(IEnumerable<VpnServer> source, int maxConcurrency = 5,
        TimeSpan? perServerTimeout = null, Action<int,int,VpnServer>? progress = null, CancellationToken cancellationToken = default);
    Task ConnectAsync(VpnServer server, TimeSpan? connectionTimeout = null, CancellationToken cancellationToken = default);
    Task DisconnectAsync();
}
public interface IUpdateService
{
    Task<UpdateInfo?> CheckAsync(string repository, CancellationToken cancellationToken = default);
    Task<string> DownloadAndVerifyAsync(UpdateInfo update, IProgress<int>? progress = null, CancellationToken cancellationToken = default);
}
public interface ISettingsRepository
{
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
public interface IAppPaths
{
    bool IsPortable { get; }
    string ApplicationDirectory { get; }
    string DataDirectory { get; }
    string SettingsFilePath { get; }
    string LogsDirectory { get; }
    string RuntimeDirectory { get; }
    string CacheDirectory { get; }
    string UpdatesDirectory { get; }
    string DiagnosticsDirectory { get; }
    string GetSafePath(string relativePath);
    string GetDirectory(string directoryName);
}
public interface IAppLogger { string LogPath { get; } void Write(string message, Exception? exception = null); }
public interface IDiagnosticsExporter { string CreatePackage(); }
public interface ISecretStore
{
    Task SetAsync(string key, string secret, CancellationToken cancellationToken = default);
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);
    Task RemoveAsync(string key, CancellationToken cancellationToken = default);
}
public interface ISingleInstanceGuard : IDisposable { bool TryAcquire(); }
public interface IWindowsSecurityContext { bool IsElevated { get; } }
public interface IWindowsPowerStatus { bool IsOnBattery { get; } bool IsPowerSaving { get; } }
public interface IResourceMonitor { ResourceSnapshot Capture(); }
public sealed record ResourceSnapshot(DateTimeOffset CapturedAt, double CpuPercent, double WorkingSetMegabytes, int HandleCount, int ThreadCount, TimeSpan ProcessUptime, bool IsOnBattery, bool IsPowerSaving);
public interface IEventBus { IDisposable Subscribe<TEvent>(Action<TEvent> handler); void Publish<TEvent>(TEvent message); }
public sealed record OperationProgress(string Operation, int Attempt, int MaximumAttempts, string State);
public interface IOperationCoordinator
{
    Task<TResult> ExecuteAsync<TResult>(string operation, Func<CancellationToken,Task<TResult>> action, int maximumRetries = 0, IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default);
    void Cancel(string operation);
}