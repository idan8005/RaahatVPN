using System.Text;
using System.Text.Json.Nodes;
using RaahatVPN.Models;
using RaahatVPN.Services;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + message);
    Console.WriteLine("PASS: " + message);
}

var vless = "vless://11111111-1111-4111-8111-111111111111@example.net:443?encryption=none&security=reality&pbk=SbVKOEMjK0sIlbwg4akyBg5mL5KZwwB-ed4eEE7YnRc&sid=1234&sni=www.example.com&fp=chrome&flow=xtls-rprx-vision&type=tcp#VLESS-Reality";

var vmessPayload = Convert.ToBase64String(Encoding.UTF8.GetBytes(
    """{"v":"2","ps":"VMess-WebSocket","add":"vmess.example.net","port":"443","id":"22222222-2222-4222-8222-222222222222","aid":"0","scy":"auto","net":"ws","type":"none","host":"cdn.example.net","path":"/ws","tls":"tls","sni":"cdn.example.net"}"""));
var vmess = "vmess://" + vmessPayload;

var trojan = "trojan://secret-password@example.org:443?security=tls&sni=example.org&type=ws&host=cdn.example.org&path=%2Fapi#Trojan-WS";
var ssUser = Convert.ToBase64String(Encoding.UTF8.GetBytes("aes-256-gcm:password"))
    .TrimEnd('=').Replace('+', '-').Replace('/', '_');
var shadowsocks = $"ss://{ssUser}@ss.example.org:8388#Shadowsocks";

var combined = string.Join("\n", vless, vmess, trojan, shadowsocks);
var parsed = SubscriptionService.ParseSubscription(combined, "test-suite");

Assert(parsed.Count == 4, "Parses VLESS, VMess, Trojan and Shadowsocks");
Assert(parsed.Any(item => item.Protocol == "vless"), "VLESS profile is identified");
Assert(parsed.Any(item => item.Protocol == "vmess"), "VMess profile is identified");
Assert(parsed.Any(item => item.Protocol == "trojan"), "Trojan profile is identified");
Assert(parsed.Any(item => item.Protocol == "shadowsocks"), "Shadowsocks profile is identified");

var vlessProfile = parsed.Single(item => item.Protocol == "vless");
Assert((string?)vlessProfile.Outbound["tls"]?["reality"]?["public_key"] == "SbVKOEMjK0sIlbwg4akyBg5mL5KZwwB-ed4eEE7YnRc",
    "VLESS Reality public key is retained");
Assert((string?)vlessProfile.Outbound["flow"] == "xtls-rprx-vision", "VLESS Vision flow is retained");

var vmessProfile = parsed.Single(item => item.Protocol == "vmess");
Assert((string?)vmessProfile.Outbound["transport"]?["type"] == "ws", "VMess WebSocket transport is retained");
Assert((string?)vmessProfile.Outbound["tls"]?["server_name"] == "cdn.example.net", "VMess SNI is retained");

var trojanProfile = parsed.Single(item => item.Protocol == "trojan");
Assert((string?)trojanProfile.Outbound["transport"]?["path"] == "/api", "Trojan WebSocket path is retained");

var tunConfig = JsonNode.Parse(SingBoxConfigBuilder.Build(vlessProfile, tun: true));
Assert((string?)tunConfig?["inbounds"]?[0]?["type"] == "tun", "TUN mode builds a sing-box TUN inbound");
Assert((bool?)tunConfig?["inbounds"]?[0]?["auto_route"] == true, "TUN mode enables automatic routes");
Assert((string?)tunConfig?["route"]?["final"] == "proxy", "All default traffic routes through the proxy");

var probeConfig = JsonNode.Parse(SingBoxConfigBuilder.Build(vlessProfile, tun: false, mixedPort: 20808));
Assert((string?)probeConfig?["inbounds"]?[0]?["type"] == "mixed", "Probe mode exposes a loopback mixed proxy");
Assert((string?)probeConfig?["inbounds"]?[0]?["listen"] == "127.0.0.1", "Probe listener is loopback-only");

var base64Subscription = Convert.ToBase64String(Encoding.UTF8.GetBytes(combined));
Assert(SubscriptionService.ParseSubscription(base64Subscription).Count == 4,
    "Decodes base64-wrapped subscription content");

var duplicates = SubscriptionService.ParseSubscription(vless + "\n" + vless);
Assert(duplicates.Count == 1, "Deduplicates repeated share links");

var feedOne = SubscriptionService.ParseSubscription(vless + "\n" + trojan, "Feed One");
var feedTwo = SubscriptionService.ParseSubscription(vless + "\n" + vmess, "Feed Two");
var unifiedList = SubscriptionService.MergeIntoSingleList([feedOne, feedTwo]);
Assert(unifiedList.Count == 3, "Merges all feed results into one unified list");
var mergedVless = unifiedList.Single(item => item.Protocol == "vless");
Assert(mergedVless.Source.Contains("Feed One") && mergedVless.Source.Contains("Feed Two"),
    "Keeps source names on the single deduplicated profile row");

var malformed = SubscriptionService.ParseSubscription(
    "not-a-profile\nvless://invalid@host:0?security=reality\nvless://bad");
Assert(malformed.Count == 0, "Rejects malformed and incomplete profiles");

var unsupportedTransport = SubscriptionService.ParseSubscription(
    "vless://11111111-1111-4111-8111-111111111111@example.net:443?security=tls&type=kcp#unsupported");
Assert(unsupportedTransport.Count == 0, "Does not silently downgrade unsupported transports");

// Run the actual sing-box binary's config validator for every supported profile
// in both proxy-probe mode and full-device TUN mode.
await using (var engine = new RaahatVPN.Services.SingBoxService())
{
    foreach (var profile in parsed)
    {
        await engine.ValidateProfileConfigurationAsync(profile, tunMode: false);
        Assert(true, $"{profile.Protocol} proxy-probe config passes official sing-box check");

        await engine.ValidateProfileConfigurationAsync(profile, tunMode: true);
        Assert(true, $"{profile.Protocol} full-tunnel config passes official sing-box check");
    }
}

var filterPending = new VpnServer
{
    Name = "Frankfurt-01",
    IpAddress = "203.0.113.10",
    Country = "Germany",
    CountryCode = "DE",
    Protocol = "vless",
    Port = 443,
    ProbeStatus = ServerListFilter.PendingStatusText
};
Assert(ServerListFilter.Matches(filterPending, "frankfurt", "vless", "pending"),
    "Server list filter matches profile name, protocol and pending state");
Assert(ServerListFilter.Matches(filterPending, "germany", "all", "pending"),
    "Server list filter searches country names");
Assert(!ServerListFilter.Matches(filterPending, null, "trojan", "all"),
    "Protocol filter excludes other protocols");
Assert(!ServerListFilter.Matches(filterPending, null, "all", "verified"),
    "Untested profiles are not classified as verified");
filterPending.IsReachable = true;
filterPending.ProbeStatus = "HTTPS verified";
Assert(ServerListFilter.Matches(filterPending, null, "vless", "verified"),
    "Verified status filter includes profiles with successful tests");
filterPending.IsReachable = false;
filterPending.ProbeStatus = "Full tunnel test failed";
Assert(ServerListFilter.Matches(filterPending, null, "all", "failed"),
    "Failed status filter includes tested profiles that failed");

var autoConnectProfiles = Enumerable.Range(1, 14)
    .Select(index => new VpnServer
    {
        Name = $"Candidate-{index:00}",
        IpAddress = $"198.51.100.{index}",
        Country = "Test",
        Protocol = index % 3 == 0 ? "trojan" : "vless",
        Port = 443,
        MeasuredLatencyMs = index * 5,
        IsReachable = true
    })
    .ToList();
autoConnectProfiles.Add(new VpnServer
{
    Name = "Unverified-fast",
    IpAddress = "198.51.100.250",
    Country = "Test",
    Protocol = "vless",
    Port = 443,
    MeasuredLatencyMs = 1,
    IsReachable = false
});
var autoCandidates = AutoConnectPolicy.SelectCandidates(autoConnectProfiles);
Assert(autoCandidates.Count == AutoConnectPolicy.MaximumCandidates,
    "Automatic connection evaluates more than four verified candidates");
Assert(autoCandidates.All(profile => profile.IsReachable),
    "Automatic connection excludes every unverified profile");
Assert(autoCandidates[0].Name == "Candidate-01",
    "Automatic connection prioritizes the lowest measured latency");
Assert(AutoConnectPolicy.SelectCandidates(autoConnectProfiles, 3).Count == 3,
    "Automatic candidate policy respects an explicit upper bound");

Console.WriteLine("All Raahat VPN subscription tests passed.");
