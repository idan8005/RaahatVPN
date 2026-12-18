using System.Net.NetworkInformation;
using System.Net.Sockets;
using RaahatVPN.Models;

namespace RaahatVPN.Services;

public sealed class ProbeService
{
    public async Task ProbeAsync(VpnServer server, CancellationToken cancellationToken = default)
    {
        server.ProbeStatus = "در حال بررسی…";
        try
        {
            if (server.Protocol.Contains("tcp", StringComparison.OrdinalIgnoreCase) && server.Port is > 0 and <= 65535)
            {
                using var client = new TcpClient();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(2.5));
                await client.ConnectAsync(server.IpAddress, server.Port, timeout.Token);
                timer.Stop();
                server.MeasuredLatencyMs = (int)timer.ElapsedMilliseconds;
                server.IsReachable = true;
                server.ProbeStatus = "TCP در دسترس";
                return;
            }

            using var ping = new Ping();
            var reply = await ping.SendPingAsync(server.IpAddress, 1600);
            if (reply.Status == IPStatus.Success)
            {
                server.MeasuredLatencyMs = (int)Math.Clamp(reply.RoundtripTime, 1, int.MaxValue);
                server.IsReachable = true;
                server.ProbeStatus = "IP پاسخ داد؛ اتصال VPN هنوز آزمایش نشده";
            }
            else
            {
                server.MeasuredLatencyMs = null;
                server.IsReachable = false;
                server.ProbeStatus = "پینگ بی‌پاسخ؛ اتصال هنگام تلاش بررسی می‌شود";
            }
        }
        catch (OperationCanceledException)
        {
            server.ProbeStatus = "مهلت بررسی تمام شد";
            server.IsReachable = false;
        }
        catch (Exception)
        {
            server.ProbeStatus = "در دسترس نیست";
            server.IsReachable = false;
        }
    }

    public async Task ProbeManyAsync(IEnumerable<VpnServer> servers, int maxConcurrency = 24, CancellationToken cancellationToken = default)
    {
        using var gate = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        var tasks = servers.Select(async server =>
        {
            await gate.WaitAsync(cancellationToken);
            try { await ProbeAsync(server, cancellationToken); }
            finally { gate.Release(); }
        });
        await Task.WhenAll(tasks);
    }
}
