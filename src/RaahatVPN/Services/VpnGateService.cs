using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using RaahatVPN.Models;

namespace RaahatVPN.Services;

public sealed class VpnGateService
{
    private sealed record Source(string Name, Uri Address);
    private sealed record SourceResult(string Name, IReadOnlyList<VpnServer> Servers, string? Error);

    // Alternate delivery paths for the same public VPN Gate directory.
    // Mirrors do not represent independent VPN operators or independent relay networks.
    private static readonly Source[] Sources =
    [
        new("VPN Gate API", new Uri("https://www.vpngate.net/api/iphone/")),
        new("AbolDev GitHub mirror", new Uri("https://raw.githubusercontent.com/AbolDev/vpngate-mirror/main/vpngate.csv")),
        new("GeorgeXie GitHub mirror", new Uri("https://raw.githubusercontent.com/GeorgeXie2333/vpngate-list-mirror/main/data/vpngate.csv")),
        new("jsDelivr mirror", new Uri("https://cdn.jsdelivr.net/gh/GeorgeXie2333/vpngate-list-mirror@latest/data/vpngate.csv")),
        new("Fastly CDN mirror", new Uri("https://fastly.jsdelivr.net/gh/GeorgeXie2333/vpngate-list-mirror@latest/data/vpngate.csv")),
        new("Gcore CDN mirror", new Uri("https://gcore.jsdelivr.net/gh/GeorgeXie2333/vpngate-list-mirror@latest/data/vpngate.csv"))
    ];

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(7) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RaahatVPN/0.1.4 (Windows; server-directory)");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/csv,text/plain,*/*");
        return client;
    }

    public async Task<ServerDirectoryResult> GetServersAsync(CancellationToken cancellationToken = default)
    {
        using var raceCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pending = Sources
            .Select(source => FetchSourceAsync(source, raceCancellation.Token))
            .ToList();
        var failures = new List<string>();

        // All mirrors point to the same public directory. Use the first valid response
        // instead of waiting for every slow mirror to finish.
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var completedTask = await Task.WhenAny(pending);
            pending.Remove(completedTask);

            SourceResult result;
            try
            {
                result = await completedTask;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            if (result.Servers.Count == 0)
            {
                failures.Add($"{result.Name}: {result.Error ?? "فهرست خالی بود."}");
                continue;
            }

            raceCancellation.Cancel();
            try { await Task.WhenAll(pending); }
            catch (OperationCanceledException) { }
            catch { }

            var merged = result.Servers
                .GroupBy(EndpointKey, StringComparer.OrdinalIgnoreCase)
                .Select(MergeDuplicateEndpoints)
                .OrderBy(server => server.RestrictedNetworkPriority)
                .ThenByDescending(server => server.Score)
                .ThenByDescending(server => server.SpeedBitsPerSecond)
                .ToArray();

            return new ServerDirectoryResult(merged, [result.Name], failures);
        }

        throw new HttpRequestException(
            "هیچ مسیر دریافت فهرست در مهلت کوتاه پاسخ معتبر نداد." +
            Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    private static async Task<SourceResult> FetchSourceAsync(Source source, CancellationToken cancellationToken)
    {
        try
        {
            // Do not reuse a cached directory snapshot. Each refresh requests a fresh
            // upstream response, including when the host is behind a CDN mirror.
            var address = new UriBuilder(source.Address)
            {
                Query = "raahat_refresh=" + Guid.NewGuid().ToString("N")
            }.Uri;
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.CacheControl = new CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true
            };
            request.Headers.Pragma.ParseAdd("no-cache");

            using var response = await Client.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentLength is long length && (length <= 0 || length > 20_000_000))
                throw new InvalidDataException("اندازهٔ فهرست خارج از محدودهٔ مجاز است.");

            var raw = await response.Content.ReadAsStringAsync(cancellationToken);
            if (raw.Length == 0 || raw.Length > 20_000_000)
                throw new InvalidDataException("پاسخ فهرست خالی یا بیش از حد بزرگ است.");

            var servers = ParseCsv(raw, source.Name);
            if (servers.Count == 0)
                throw new InvalidDataException("هیچ پروفایل معتبر OpenVPN در فهرست پیدا نشد.");

            return new SourceResult(source.Name, servers, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new SourceResult(source.Name, Array.Empty<VpnServer>(), exception.Message);
        }
    }

    private static List<VpnServer> ParseCsv(string raw, string sourceName)
    {
        var lines = raw.TrimStart('\uFEFF').Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var headerIndex = Array.FindIndex(lines,
            line => line.TrimStart().StartsWith("#HostName,", StringComparison.OrdinalIgnoreCase));
        if (headerIndex < 0)
            throw new InvalidDataException("ساختار CSV شناخته‌شده نیست.");

        var headers = ParseCsvLine(lines[headerIndex].Trim().TrimStart('#'));
        var index = headers.Select((name, position) => (name, position))
            .GroupBy(item => item.name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().position, StringComparer.OrdinalIgnoreCase);

        string Field(IReadOnlyList<string> fields, string key)
            => index.TryGetValue(key, out var position) && position < fields.Count ? fields[position] : "";

        long Number(IReadOnlyList<string> fields, string key)
            => long.TryParse(Field(fields, key), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var value) ? value : 0;

        var servers = new List<VpnServer>();
        for (var lineNumber = headerIndex + 1; lineNumber < lines.Length; lineNumber++)
        {
            var line = lines[lineNumber].Trim();
            if (line.Length == 0 || line.StartsWith('*') || line.StartsWith('#'))
                continue;

            var fields = ParseCsvLine(line);
            var ip = Field(fields, "IP");
            var encodedConfig = Field(fields, "OpenVPN_ConfigData_Base64");
            if (!IPAddress.TryParse(ip, out _) || string.IsNullOrWhiteSpace(encodedConfig))
                continue;

            string decoded;
            try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(encodedConfig)); }
            catch (FormatException) { continue; }

            if (decoded.Length < 40 || !decoded.Contains("client", StringComparison.OrdinalIgnoreCase))
                continue;

            var protocol = "udp";
            var port = 0;
            foreach (var configLine in decoded.Replace("\r", "").Split('\n'))
            {
                var parts = configLine.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && parts[0].Equals("proto", StringComparison.OrdinalIgnoreCase))
                    protocol = parts[1].ToLowerInvariant();

                if (parts.Length >= 3 &&
                    parts[0].Equals("remote", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPort) &&
                    parsedPort is > 0 and <= 65535)
                {
                    port = parsedPort;
                    break;
                }
            }

            if (port == 0 ||
                (!protocol.StartsWith("tcp", StringComparison.OrdinalIgnoreCase) &&
                 !protocol.StartsWith("udp", StringComparison.OrdinalIgnoreCase)))
                continue;

            servers.Add(new VpnServer
            {
                HostName = Field(fields, "HostName"),
                IpAddress = ip,
                Country = Field(fields, "CountryLong"),
                CountryCode = Field(fields, "CountryShort"),
                Score = Number(fields, "Score"),
                SourcePingMs = Number(fields, "Ping") > 0 ? Number(fields, "Ping") : null,
                SpeedBitsPerSecond = Number(fields, "Speed"),
                Sessions = (int)Math.Clamp(Number(fields, "NumVpnSessions"), 0, int.MaxValue),
                UptimeMilliseconds = Number(fields, "Uptime"),
                Protocol = protocol,
                Port = port,
                ConfigBase64 = encodedConfig,
                Sources = [sourceName]
            });
        }

        return servers;
    }

    private static string EndpointKey(VpnServer server)
    {
        var transport = server.Protocol.StartsWith("tcp", StringComparison.OrdinalIgnoreCase) ? "tcp" : "udp";
        return $"{server.IpAddress}|{server.Port}|{transport}";
    }

    private static VpnServer MergeDuplicateEndpoints(IGrouping<string, VpnServer> group)
    {
        var entries = group.ToArray();
        var best = entries
            .OrderByDescending(server => server.Score)
            .ThenByDescending(server => server.SpeedBitsPerSecond)
            .First();

        var pings = entries.Where(server => server.SourcePingMs.HasValue)
            .Select(server => server.SourcePingMs!.Value)
            .ToArray();

        return new VpnServer
        {
            HostName = best.HostName,
            IpAddress = best.IpAddress,
            Country = best.Country,
            CountryCode = best.CountryCode,
            Score = entries.Max(server => server.Score),
            SourcePingMs = pings.Length == 0 ? null : pings.Min(),
            SpeedBitsPerSecond = entries.Max(server => server.SpeedBitsPerSecond),
            Sessions = entries.Max(server => server.Sessions),
            UptimeMilliseconds = entries.Max(server => server.UptimeMilliseconds),
            Protocol = best.Protocol,
            Port = best.Port,
            ConfigBase64 = best.ConfigBase64,
            Sources = entries.SelectMany(server => server.Sources)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(source => source)
                .ToArray()
        };
    }

    private static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        var value = new StringBuilder();
        var quoted = false;

        for (var position = 0; position < line.Length; position++)
        {
            var character = line[position];
            if (character == '"')
            {
                if (quoted && position + 1 < line.Length && line[position + 1] == '"')
                {
                    value.Append('"');
                    position++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (character == ',' && !quoted)
            {
                result.Add(value.ToString());
                value.Clear();
            }
            else
            {
                value.Append(character);
            }
        }

        result.Add(value.ToString());
        return result;
    }
}

public sealed record ServerDirectoryResult(
    IReadOnlyList<VpnServer> Servers,
    IReadOnlyList<string> SuccessfulSources,
    IReadOnlyList<string> FailedSources);
