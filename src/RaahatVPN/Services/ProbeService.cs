using RaahatVPN.Models;

namespace RaahatVPN.Services;

public sealed class ProbeService
{
    public async Task<IReadOnlyList<VpnServer>> ValidateManyAsync(
        IEnumerable<VpnServer> source,
        int maxConcurrency = 12,
        TimeSpan? perServerTimeout = null,
        Action<int, int, VpnServer>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (OpenVpnService.FindOpenVpn() is null)
            throw new FileNotFoundException(
                "OpenVPN Community نصب نیست. از بخش تنظیمات، موتور اتصال را نصب کنید.");

        var servers = source.ToArray();
        if (servers.Length == 0)
            return Array.Empty<VpnServer>();

        var timeout = perServerTimeout ?? TimeSpan.FromSeconds(4.5);
        using var gate = new SemaphoreSlim(Math.Clamp(maxConcurrency, 1, 24));
        var completed = 0;

        var tasks = servers.Select(async server =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                server.IsReachable = false;
                server.ProbeStatus = "در حال آزمون سریع OpenVPN…";
                try
                {
                    var handshakeLatency = await OpenVpnService.ValidateServerAsync(
                        server, timeout, cancellationToken);
                    if (handshakeLatency.HasValue)
                    {
                        server.MeasuredLatencyMs = handshakeLatency.Value;
                        server.IsReachable = true;
                        server.ProbeStatus = "پاسخ OpenVPN و احراز هویت موفق";
                    }
                    else
                    {
                        server.MeasuredLatencyMs = null;
                        server.IsReachable = false;
                        server.ProbeStatus = "در آزمون سریع پاسخ نداد";
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    server.MeasuredLatencyMs = null;
                    server.IsReachable = false;
                    server.ProbeStatus = "آزمون OpenVPN ناموفق";
                }
                finally
                {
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
