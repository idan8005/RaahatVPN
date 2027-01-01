using RaahatVPN.Models;
namespace RaahatVPN.Services;
public sealed record ServerDirectoryResult(IReadOnlyList<VpnServer> Servers, IReadOnlyList<string> SuccessfulSources, IReadOnlyList<string> FailedSources);