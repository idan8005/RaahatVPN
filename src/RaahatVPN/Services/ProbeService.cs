using RaahatVPN.Models;

namespace RaahatVPN.Services;

public sealed class ProbeService
{
    public async Task<IReadOnlyList<VpnServer>> ValidateManyAsync(
        IEnumerable<VpnServer> source,
        int maxConcurrency = 16,
        TimeSpan? perServerTimeout = null,
        Action<int, int, VpnServer>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var servers = source.ToArray();
        if (servers.Length == 0)
            return Array.Empty<VpnServer>();

        var timeout = perServerTimeout ?? TimeSpan.FromSeconds(9);
        using var gate = new SemaphoreSlim(Math.Clamp(maxConcurrency, 1, 32));
        var completed = 0;

        var tasks = servers.Select(async server =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                server.IsReachable = false;
                server.ProbeStatus = "در حال آزمون اتصال OpenVPN…";
                var started = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var handshakeLatency = await OpenVpnService.ValidateServerAsync(
                        server, timeout, cancellationToken);
                    if (handshakeLatency.HasValue)
                    {
                        server.MeasuredLatencyMs = handshakeLatency.Value;
                        server.IsReachable = true;
                        server.ProbeStatus = "آزمون احراز هویت و تونل موفق";
                    }
                    else
                    {
                        server.MeasuredLatencyMs = null;
                        server.IsReachable = false;
                        server.ProbeStatus = "سرور غیرفعال یا اتصال ناموفق";
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    server.MeasuredLatencyMs = null;
                    server.IsReachable = false;
                    server.ProbeStatus = "سرور غیرفعال یا پروفایل نامعتبر";
                }
                finally
                {
                    started.Stop();
                    var done = Interlocked.Increment(ref completed);
                    progress?.Invoke(done, servers.Length, server);
                }
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks);
        return servers.Where(server => server.IsReachable).ToArray();
    }
}
