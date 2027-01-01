using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RaahatVPN.Models;

namespace RaahatVPN.Services;

public sealed class SubscriptionService
{
    private sealed record SubscriptionSource(string Name, Uri Url);
    private sealed record SourceResult(string Name, string Url, IReadOnlyList<VpnServer> Servers, string? Error);

    // All sources, including CDN mirrors, feed a single deduplicated server collection.
    private static readonly SubscriptionSource[] Sources =
    [
        new("Verified Iran", new Uri("https://raw.githubusercontent.com/morpheusadam/v2ray-config/main/subs/bundles/verified-iran.txt")),
        new("Verified Iran CDN", new Uri("https://cdn.jsdelivr.net/gh/morpheusadam/v2ray-config@main/subs/bundles/verified-iran.txt")),
        new("Config Collector Iran", new Uri("https://raw.githubusercontent.com/miladtahanian/Config-Collector/main/mixed_iran.txt")),
        new("Config Collector CDN", new Uri("https://cdn.jsdelivr.net/gh/miladtahanian/Config-Collector@main/mixed_iran.txt"))
    ];

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(14) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RaahatVPN/0.2.0 (subscription-import)");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/plain,*/*");
        return client;
    }

    public async Task<ServerDirectoryResult> GetServersAsync(CancellationToken cancellationToken = default)
    {
        var tasks = Sources.Select(source => FetchSourceAsync(source, cancellationToken)).ToArray();
        var results = await Task.WhenAll(tasks);
        var valid = results.Where(result => result.Servers.Count > 0).ToArray();

        if (valid.Length == 0)
        {
            var details = string.Join(Environment.NewLine,
                results.Select(result => $"{result.Name}: {result.Error ?? "پروفایل معتبری دریافت نشد."}"));
            throw new HttpRequestException("هیچ سابسکریپشن معتبری دریافت نشد." + Environment.NewLine + details);
        }

        var ordered = MergeIntoSingleList(valid.Select(result => result.Servers));

        return new ServerDirectoryResult(
            ordered,
            valid.Select(result => result.Name).ToArray(),
            results.Where(result => result.Servers.Count == 0)
                .Select(result => $"{result.Name}: {result.Error ?? "پاسخ معتبری نداشت."}")
                .ToArray());
    }

    public static IReadOnlyList<VpnServer> MergeIntoSingleList(
        IEnumerable<IReadOnlyList<VpnServer>> feeds, int maximumProfiles = 5000)
    {
        ArgumentNullException.ThrowIfNull(feeds);
        var lists = feeds.Select(feed => feed ?? Array.Empty<VpnServer>()).ToArray();
        var unique = new Dictionary<string, VpnServer>(StringComparer.OrdinalIgnoreCase);
        var orderedKeys = new List<string>();
        var longestFeed = lists.Length == 0 ? 0 : lists.Max(feed => feed.Count);

        // Interleave each source so the initial test batch is not dominated by one feed.
        for (var index = 0; index < longestFeed; index++)
        {
            foreach (var feed in lists)
            {
                if (index >= feed.Count) continue;
                var server = feed[index];
                var key = BuildIdentityKey(server);

                if (unique.TryGetValue(key, out var existing))
                {
                    unique[key] = new VpnServer
                    {
                        Name = existing.Name,
                        IpAddress = existing.IpAddress,
                        Country = existing.Country,
                        CountryCode = existing.CountryCode,
                        Protocol = existing.Protocol,
                        Port = existing.Port,
                        Source = string.Join(" + ", new[] { existing.Source, server.Source }
                            .Where(value => !string.IsNullOrWhiteSpace(value))
                            .Distinct(StringComparer.OrdinalIgnoreCase)),
                        SourceUrl = existing.SourceUrl,
                        Identity = existing.Identity,
                        Outbound = (JsonObject)existing.Outbound.DeepClone()
                    };
                }
                else
                {
                    unique[key] = server;
                    orderedKeys.Add(key);
                }
            }
        }

        return orderedKeys.Take(Math.Clamp(maximumProfiles, 1, 5000))
            .Select(key => unique[key])
            .ToArray();
    }

    private static async Task<SourceResult> FetchSourceAsync(
        SubscriptionSource source, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, source.Url);
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
            request.Headers.Pragma.ParseAdd("no-cache");
            using var response = await Client.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentLength is long length && (length <= 0 || length > 8_000_000))
                throw new InvalidDataException("حجم سابسکریپشن خارج از محدوده مجاز است.");

            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (text.Length == 0 || text.Length > 8_000_000)
                throw new InvalidDataException("پاسخ سابسکریپشن خالی یا بیش از حد بزرگ است.");

            var servers = ParseSubscription(text, source.Name, source.Url.ToString());
            if (servers.Count == 0)
                throw new InvalidDataException("هیچ لینک VLESS، VMess، Trojan یا Shadowsocks معتبر پیدا نشد.");

            return new SourceResult(source.Name, source.Url.ToString(), servers, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new SourceResult(source.Name, source.Url.ToString(), Array.Empty<VpnServer>(), ex.Message);
        }
    }

    public static IReadOnlyList<VpnServer> ParseSubscription(string text, string sourceName = "Custom", string sourceUrl = "")
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > 8_000_000) throw new InvalidDataException("حجم سابسکریپشن بیش از حد مجاز است.");

        text = text.Trim().TrimStart('\uFEFF');
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            var decoded = TryDecodeBase64Text(text);
            if (decoded is not null && decoded.Contains("://", StringComparison.Ordinal))
                text = decoded;
        }

        var result = new List<VpnServer>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawLine in text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//", StringComparison.Ordinal))
                continue;

            try
            {
                var server = ParseShareLink(line, sourceName, sourceUrl);
                if (server is null) continue;

                var key = BuildIdentityKey(server);
                if (seen.Add(key)) result.Add(server);
                if (result.Count >= 2000) break;
            }
            catch
            {
                // Ignore malformed or unsupported lines without aborting the whole feed.
            }
        }

        return result;
    }

    private static string BuildIdentityKey(VpnServer server)
    {
        // Include transport, TLS, REALITY keys, path, SNI and credentials.
        // Two share links to the same endpoint can still be different profiles.
        return server.Outbound.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    private static VpnServer? ParseShareLink(string line, string sourceName, string sourceUrl)
    {
        if (line.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
            return ParseVmess(line, sourceName, sourceUrl);

        if (!Uri.TryCreate(line, UriKind.Absolute, out var uri))
            return null;

        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is not ("vless" or "trojan" or "ss" or "shadowsocks"))
            return null;

        if (scheme is "ss" or "shadowsocks")
            return ParseShadowsocks(line, uri, sourceName, sourceUrl);

        var query = ParseQuery(uri.Query);
        var network = query.GetValueOrDefault("type", "tcp");
        if (!IsSupportedTransport(network)) return null;
        var host = uri.Host;
        var port = uri.Port;
        var user = Uri.UnescapeDataString(uri.UserInfo);
        var name = GetRemark(uri.Fragment);
        if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535 || string.IsNullOrWhiteSpace(user))
            return null;

        var outbound = new JsonObject
        {
            ["type"] = scheme == "vless" ? "vless" : "trojan",
            ["tag"] = "proxy",
            ["server"] = host,
            ["server_port"] = port
        };

        if (scheme == "vless")
        {
            if (!Guid.TryParse(user, out _)) return null;
            outbound["uuid"] = user;
            if (query.TryGetValue("flow", out var flow) &&
                flow.Equals("xtls-rprx-vision", StringComparison.OrdinalIgnoreCase))
                outbound["flow"] = flow;
            if (query.TryGetValue("encryption", out var encryption) && encryption != "none")
                return null;
        }
        else
        {
            outbound["password"] = user;
        }

        var security = query.GetValueOrDefault("security", scheme == "trojan" ? "tls" : "").ToLowerInvariant();
        if (scheme == "trojan" || security is "tls" or "reality")
        {
            var tls = BuildTls(host, query, security == "reality");
            if (tls is null) return null;
            outbound["tls"] = tls;
        }

        ApplyTransport(outbound, query);
        return CreateServer(name, host, port, scheme == "ss" ? "shadowsocks" : scheme,
            sourceName, sourceUrl, outbound);
    }

    private static VpnServer? ParseVmess(string line, string sourceName, string sourceUrl)
    {
        var payload = line["vmess://".Length..].Split('#')[0].Trim();
        var jsonText = TryDecodeBase64Text(payload);
        if (jsonText is null) return null;

        using var document = JsonDocument.Parse(jsonText);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        var host = ReadString(root, "add");
        var portText = ReadString(root, "port");
        var id = ReadString(root, "id");
        if (string.IsNullOrWhiteSpace(host) || !int.TryParse(portText, out var port) ||
            port is < 1 or > 65535 || !Guid.TryParse(id, out _))
            return null;

        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["security"] = ReadString(root, "tls").Equals("tls", StringComparison.OrdinalIgnoreCase) ? "tls" : "",
            ["sni"] = FirstNonEmpty(ReadString(root, "sni"), ReadString(root, "host")),
            ["fp"] = ReadString(root, "fp"),
            ["type"] = ReadString(root, "net"),
            ["host"] = ReadString(root, "host"),
            ["path"] = ReadString(root, "path"),
            ["serviceName"] = ReadString(root, "path"),
            ["allowInsecure"] = ReadString(root, "allowInsecure")
        };

        if (!IsSupportedTransport(query["type"])) return null;

        var outbound = new JsonObject
        {
            ["type"] = "vmess",
            ["tag"] = "proxy",
            ["server"] = host,
            ["server_port"] = port,
            ["uuid"] = id,
            ["alter_id"] = ReadInt(root, "aid"),
            ["security"] = NormalizeVmessSecurity(ReadString(root, "scy"))
        };

        if (query["security"] == "tls")
        {
            var tls = BuildTls(host, query, false);
            if (tls is null) return null;
            outbound["tls"] = tls;
        }

        ApplyTransport(outbound, query);
        var name = FirstNonEmpty(ReadString(root, "ps"), GetRemark(line.Contains('#') ? line[(line.IndexOf('#') + 1)..] : ""), $"{host}:{port}");
        return CreateServer(name, host, port, "vmess", sourceName, sourceUrl, outbound);
    }

    private static VpnServer? ParseShadowsocks(string line, Uri uri, string sourceName, string sourceUrl)
    {
        var noFragment = line.Split('#')[0];
        var authority = noFragment["ss://".Length..];
        var ssQuery = ParseQuery(noFragment.Contains('?') ? noFragment[(noFragment.IndexOf('?') + 1)..] : "");
        if (ssQuery.TryGetValue("plugin", out var plugin) && !string.IsNullOrWhiteSpace(plugin))
            return null;
        string userInfo;
        string endpoint;

        var at = authority.LastIndexOf('@');
        if (at >= 0)
        {
            userInfo = authority[..at];
            endpoint = authority[(at + 1)..].Split('?')[0];
            var decodedUser = TryDecodeBase64Text(userInfo);
            if (decodedUser is not null && decodedUser.Contains(':'))
                userInfo = decodedUser;
        }
        else
        {
            var decoded = TryDecodeBase64Text(authority.Split('?')[0]);
            if (decoded is null) return null;
            var decodedAt = decoded.LastIndexOf('@');
            if (decodedAt < 0) return null;
            userInfo = decoded[..decodedAt];
            endpoint = decoded[(decodedAt + 1)..];
        }

        var separator = userInfo.IndexOf(':');
        if (separator <= 0) return null;
        var method = Uri.UnescapeDataString(userInfo[..separator]);
        var password = Uri.UnescapeDataString(userInfo[(separator + 1)..]);
        if (string.IsNullOrWhiteSpace(method) || string.IsNullOrWhiteSpace(password)) return null;

        if (!Uri.TryCreate("ss://" + endpoint, UriKind.Absolute, out var target) ||
            string.IsNullOrWhiteSpace(target.Host) || target.Port is < 1 or > 65535)
            return null;

        var outbound = new JsonObject
        {
            ["type"] = "shadowsocks",
            ["tag"] = "proxy",
            ["server"] = target.Host,
            ["server_port"] = target.Port,
            ["method"] = method,
            ["password"] = password
        };
        var name = GetRemark(uri.Fragment);
        return CreateServer(name, target.Host, target.Port, "shadowsocks", sourceName, sourceUrl, outbound);
    }

    private static JsonObject? BuildTls(string host, IReadOnlyDictionary<string, string> query, bool reality)
    {
        var serverName = FirstNonEmpty(query.GetValueOrDefault("sni"), query.GetValueOrDefault("peer"),
            query.GetValueOrDefault("host"), host);

        var tls = new JsonObject
        {
            ["enabled"] = true,
            ["server_name"] = serverName
        };

        if (query.TryGetValue("alpn", out var alpn) && !string.IsNullOrWhiteSpace(alpn))
        {
            var values = alpn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (values.Length > 0)
                tls["alpn"] = new JsonArray(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        }

        if (query.TryGetValue("fp", out var fingerprint) &&
            RegexLikeFingerprint(fingerprint))
        {
            tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = fingerprint };
        }

        if (query.TryGetValue("allowInsecure", out var insecure) && insecure is "1" or "true")
            tls["insecure"] = true;

        if (reality)
        {
            var publicKey = FirstNonEmpty(query.GetValueOrDefault("pbk"), query.GetValueOrDefault("publicKey"));
            if (string.IsNullOrWhiteSpace(publicKey)) return null;
            var shortId = FirstNonEmpty(query.GetValueOrDefault("sid"), query.GetValueOrDefault("shortId"));
            if (shortId.Length > 8 || shortId.Any(character => !Uri.IsHexDigit(character))) return null;
            tls["reality"] = new JsonObject
            {
                ["enabled"] = true,
                ["public_key"] = publicKey,
                ["short_id"] = shortId
            };
        }

        return tls;
    }

    private static void ApplyTransport(JsonObject outbound, IReadOnlyDictionary<string, string> query)
    {
        var network = query.GetValueOrDefault("type", "tcp").ToLowerInvariant();
        if (network is "ws")
        {
            var headers = new JsonObject();
            var hostHeader = FirstNonEmpty(query.GetValueOrDefault("host"), query.GetValueOrDefault("authority"));
            if (!string.IsNullOrWhiteSpace(hostHeader)) headers["Host"] = hostHeader;
            var transport = new JsonObject { ["type"] = "ws" };
            var path = query.GetValueOrDefault("path");
            if (!string.IsNullOrWhiteSpace(path)) transport["path"] = path;
            if (headers.Count > 0) transport["headers"] = headers;
            outbound["transport"] = transport;
        }
        else if (network is "grpc")
        {
            var service = FirstNonEmpty(query.GetValueOrDefault("serviceName"), query.GetValueOrDefault("service_name"));
            if (!string.IsNullOrWhiteSpace(service))
                outbound["transport"] = new JsonObject { ["type"] = "grpc", ["service_name"] = service };
        }
        else if (network is "httpupgrade")
        {
            var transport = new JsonObject { ["type"] = "httpupgrade" };
            var path = query.GetValueOrDefault("path");
            var host = FirstNonEmpty(query.GetValueOrDefault("host"), query.GetValueOrDefault("authority"));
            if (!string.IsNullOrWhiteSpace(path)) transport["path"] = path;
            if (!string.IsNullOrWhiteSpace(host)) transport["host"] = host;
            outbound["transport"] = transport;
        }
        else if (network is "tcp" or "")
        {
            // Default transport: raw TCP.
        }
        else if (network is "http")
        {
            var transport = new JsonObject { ["type"] = "http" };
            var path = query.GetValueOrDefault("path");
            var host = query.GetValueOrDefault("host");
            if (!string.IsNullOrWhiteSpace(path)) transport["path"] = path;
            if (!string.IsNullOrWhiteSpace(host))
                transport["host"] = new JsonArray(host.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(value => (JsonNode?)JsonValue.Create(value.Trim())).ToArray());
            outbound["transport"] = transport;
        }
        // Unsupported transports (mKCP, QUIC, domain sockets, etc.) are intentionally not
        // silently converted to TCP; parser rejects them before this point.
    }

    private static VpnServer CreateServer(
        string name, string host, int port, string protocol, string sourceName, string sourceUrl, JsonObject outbound)
    {
        var identity = FirstNonEmpty(
            (string?)outbound["uuid"],
            (string?)outbound["password"],
            (string?)outbound["method"],
            "anonymous");
        return new VpnServer
        {
            Name = string.IsNullOrWhiteSpace(name) ? $"{protocol.ToUpperInvariant()} {host}" : name,
            IpAddress = host,
            Country = string.IsNullOrWhiteSpace(name) ? host : name,
            Protocol = protocol,
            Port = port,
            Source = sourceName,
            SourceUrl = sourceUrl,
            Identity = identity,
            Outbound = outbound
        };
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = item.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0].Replace('+', ' '));
            var value = pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : "";
            if (key.Length > 0) result[key] = value;
        }
        return result;
    }

    private static string? TryDecodeBase64Text(string value)
    {
        try
        {
            var normalized = value.Replace('-', '+').Replace('_', '/').Trim();
            normalized = normalized.PadRight(normalized.Length + ((4 - normalized.Length % 4) % 4), '=');
            var bytes = Convert.FromBase64String(normalized);
            var decoded = Encoding.UTF8.GetString(bytes).Trim();
            return decoded.Any(character => character == '\uFFFD') ? null : decoded;
        }
        catch { return null; }
    }

    private static string GetRemark(string fragment)
    {
        if (string.IsNullOrWhiteSpace(fragment)) return "";
        try { return Uri.UnescapeDataString(fragment.TrimStart('#').Replace('+', ' ')); }
        catch { return fragment.TrimStart('#'); }
    }

    private static string ReadString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return "";
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => ""
        };
    }

    private static int ReadInt(JsonElement element, string property)
        => int.TryParse(ReadString(element, property), out var value) ? Math.Clamp(value, 0, 65535) : 0;

    private static string NormalizeVmessSecurity(string value)
        => value.ToLowerInvariant() switch
        {
            "none" => "none",
            "zero" => "zero",
            "aes-128-gcm" => "aes-128-gcm",
            "chacha20-poly1305" => "chacha20-poly1305",
            "aes-128-ctr" => "aes-128-ctr",
            _ => "auto"
        };

    private static bool IsSupportedTransport(string? network)
        => (network ?? "tcp").Trim().ToLowerInvariant() is "" or "tcp" or "ws" or "grpc" or "http" or "httpupgrade";

    private static bool RegexLikeFingerprint(string value)
        => value.Length <= 32 && value.All(character => char.IsLetterOrDigit(character) || character is '-' or '_');

    private static string FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";
}

public sealed record ServerDirectoryResult(
    IReadOnlyList<VpnServer> Servers,
    IReadOnlyList<string> SuccessfulSources,
    IReadOnlyList<string> FailedSources);
