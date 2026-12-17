using System.Globalization;
using System.Net.Http;
using System.Text;
using RaahatVPN.Models;

namespace RaahatVPN.Services;

public sealed class VpnGateService
{
    private static readonly Uri ApiUri = new("https://www.vpngate.net/api/iphone/");
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RaahatVPN/0.0.3 (Windows)");
        return client;
    }

    public async Task<IReadOnlyList<VpnServer>> GetServersAsync(CancellationToken cancellationToken = default)
    {
        using var response = await Client.GetAsync(ApiUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        var raw = await response.Content.ReadAsStringAsync(cancellationToken);
        var lines = raw.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var headerIndex = Array.FindIndex(lines, line => line.TrimStart().StartsWith("#HostName,", StringComparison.OrdinalIgnoreCase));
        if (headerIndex < 0) throw new InvalidDataException("ساختار پاسخ VPN Gate شناخته‌شده نیست.");

        var headers = ParseCsv(lines[headerIndex].Trim().TrimStart('#'));
        var index = headers.Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i, StringComparer.OrdinalIgnoreCase);
        string Field(IReadOnlyList<string> fields, string key)
            => index.TryGetValue(key, out var i) && i < fields.Count ? fields[i] : "";
        long Number(IReadOnlyList<string> fields, string key)
            => long.TryParse(Field(fields, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;

        var servers = new List<VpnServer>();
        for (var lineNo = headerIndex + 1; lineNo < lines.Length; lineNo++)
        {
            var line = lines[lineNo].Trim();
            if (line.Length == 0 || line.StartsWith('*') || line.StartsWith('#')) continue;
            var fields = ParseCsv(line);
            var ip = Field(fields, "IP");
            var encodedConfig = Field(fields, "OpenVPN_ConfigData_Base64");
            if (!System.Net.IPAddress.TryParse(ip, out _) || string.IsNullOrWhiteSpace(encodedConfig)) continue;
            string decoded;
            try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(encodedConfig)); }
            catch (FormatException) { continue; }
            if (decoded.Length < 40 || !decoded.Contains("client", StringComparison.OrdinalIgnoreCase)) continue;

            var protocol = "udp";
            var port = 1194;
            bool foundRemote = false;
            foreach (var configLine in decoded.Split('\n'))
            {
                var p = configLine.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 2 && p[0].Equals("proto", StringComparison.OrdinalIgnoreCase))
                    protocol = p[1].ToLowerInvariant();
                if (!foundRemote && p.Length >= 3 && p[0].Equals("remote", StringComparison.OrdinalIgnoreCase) && int.TryParse(p[2], out var parsedPort))
                {
                    port = parsedPort;
                    foundRemote = true;
                }
            }

            if (!foundRemote || port is < 1 or > 65535 ||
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
                ConfigBase64 = encodedConfig
            });
        }
        return servers
            .GroupBy(x => x.IpAddress, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.Score).First())
            .OrderByDescending(x => x.Score)
            .ToArray();
    }

    private static List<string> ParseCsv(string line)
    {
        var result = new List<string>();
        var value = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { value.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (c == ',' && !quoted) { result.Add(value.ToString()); value.Clear(); }
            else value.Append(c);
        }
        result.Add(value.ToString());
        return result;
    }
}
