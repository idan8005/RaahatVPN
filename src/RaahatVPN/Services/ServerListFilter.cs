using RaahatVPN.Models;

namespace RaahatVPN.Services;

/// <summary>
/// Pure filtering rules for the unified server list. Keeping this logic outside
/// the WPF window makes protocol and validation filters deterministic and testable.
/// </summary>
public static class ServerListFilter
{
    public const string PendingStatusText = "در انتظار آزمون";

    public static bool Matches(
        VpnServer server,
        string? query,
        string? protocol,
        string? validationStatus)
    {
        ArgumentNullException.ThrowIfNull(server);

        var term = query?.Trim();
        if (!string.IsNullOrWhiteSpace(term) &&
            !Contains(server.Country, term, StringComparison.CurrentCultureIgnoreCase) &&
            !Contains(server.IpAddress, term, StringComparison.OrdinalIgnoreCase) &&
            !Contains(server.DisplayName, term, StringComparison.CurrentCultureIgnoreCase) &&
            !Contains(server.CountryCode, term, StringComparison.OrdinalIgnoreCase) &&
            !Contains(server.Protocol, term, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrWhiteSpace(protocol) &&
            !protocol.Equals("all", StringComparison.OrdinalIgnoreCase) &&
            !server.Protocol.Equals(protocol, StringComparison.OrdinalIgnoreCase))
            return false;

        var isPending = !server.IsReachable &&
                        server.ProbeStatus.Equals(PendingStatusText, StringComparison.Ordinal);
        return validationStatus?.ToLowerInvariant() switch
        {
            "verified" => server.IsReachable,
            "pending" => isPending,
            "failed" => !server.IsReachable && !isPending,
            _ => true
        };
    }

    private static bool Contains(string? source, string value, StringComparison comparison)
        => !string.IsNullOrEmpty(source) && source.Contains(value, comparison);
}
