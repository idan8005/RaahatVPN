using RaahatVPN.Models;

namespace RaahatVPN.Services;

/// <summary>
/// Selects automatic-connection candidates from the single unified server list.
/// Only profiles that passed the real proxy HTTPS test are eligible.
/// </summary>
public static class AutoConnectPolicy
{
    public const int MaximumCandidates = 10;

    public static IReadOnlyList<VpnServer> SelectCandidates(
        IEnumerable<VpnServer> servers,
        int maximumCandidates = MaximumCandidates)
    {
        ArgumentNullException.ThrowIfNull(servers);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumCandidates, 1);

        return servers
            .Where(server => server is not null && server.IsReachable)
            .OrderBy(server => server.MeasuredLatencyMs ?? int.MaxValue)
            .ThenBy(server => server.Protocol.Equals("vless", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(server => server.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(maximumCandidates)
            .ToArray();
    }
}
