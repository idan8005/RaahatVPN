using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RaahatVPN.Models;

namespace RaahatVPN.Services;

public sealed class SingBoxService : IAsyncDisposable
{
    private const string ReleasesApi = "https://api.github.com/repos/SagerNet/sing-box/releases/latest";
    private static readonly Uri[] WintunUrls =
    [
        new("https://www.wintun.net/builds/wintun-0.14.1.zip"),
        new("https://pkgs.netbird.io/wintun/wintun-0.14.1.zip")
    ];
    private const string WintunSha256 = "07c256185d6ee3652e09fa55c0b673e2624b565e02c4b9091c79ca7d2f24ef51";
    private const long MaxRuntimeArchiveBytes = 90L * 1024 * 1024;
    private const long MaxWintunArchiveBytes = 8L * 1024 * 1024;

    private static readonly HttpClient Http = CreateHttpClient();
    private delegate bool ConsoleControlHandler(uint controlType);
    private static readonly ConsoleControlHandler IgnoreConsoleControl = _ => true;
    private readonly SemaphoreSlim _runtimeGate = new(1, 1);
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private Process? _process;
    private string? _sessionDirectory;
    private CancellationTokenSource? _connectCancellation;
    private bool _disposed;

    public bool IsRunning => _process is { HasExited: false };
    public event Action<string>? LogReceived;
    public event Action<bool>? ConnectionStateChanged;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RaahatVPN/0.2.0 (sing-box-runtime)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public async Task<string> EnsureRuntimeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("موتور تونل راحت VPN فقط روی ویندوز پشتیبانی می‌شود.");

        await _runtimeGate.WaitAsync(cancellationToken);
        try
        {
            var runtimeRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RaahatVPN", "Runtime");
            Directory.CreateDirectory(runtimeRoot);

            var currentExe = Path.Combine(runtimeRoot, "sing-box.exe");
            var currentWintun = Path.Combine(runtimeRoot, "wintun.dll");
            var versionFile = Path.Combine(runtimeRoot, "sing-box.version");

            JsonDocument? releaseDocument = null;
            try
            {
                using var response = await Http.GetAsync(ReleasesApi, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                releaseDocument = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            }
            catch when (File.Exists(currentExe) && File.Exists(currentWintun))
            {
                LogReceived?.Invoke("دسترسی به صفحه نسخه جدید sing-box ممکن نشد؛ از نسخه نصب‌شده استفاده می‌شود.");
                return currentExe;
            }

            using (releaseDocument)
            {
                var root = releaseDocument!.RootElement;
                var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
                var assets = root.GetProperty("assets").EnumerateArray().ToArray();
                var asset = assets.FirstOrDefault(item =>
                    item.TryGetProperty("name", out var name) &&
                    name.GetString()?.Equals($"sing-box-{tag?.TrimStart('v')}-windows-amd64.zip",
                        StringComparison.OrdinalIgnoreCase) == true);

                var downloadUrl = asset.ValueKind == JsonValueKind.Undefined ? null :
                    asset.GetProperty("browser_download_url").GetString();
                var digest = asset.ValueKind == JsonValueKind.Undefined ||
                             !asset.TryGetProperty("digest", out var digestElement)
                    ? null : digestElement.GetString();

                if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(downloadUrl) ||
                    !Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) ||
                    uri.Scheme != Uri.UriSchemeHttps ||
                    !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                    !uri.AbsolutePath.StartsWith("/SagerNet/sing-box/releases/download/", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("اطلاعات انتشار رسمی sing-box معتبر نیست.");

                if (File.Exists(currentExe) && File.Exists(currentWintun) &&
                    File.Exists(versionFile) &&
                    (await File.ReadAllTextAsync(versionFile, cancellationToken)).Trim() == tag)
                    return currentExe;

                if (string.IsNullOrWhiteSpace(digest) || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("انتشار sing-box فاقد SHA-256 رسمی است.");

                var expectedHash = digest["sha256:".Length..];
                if (expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit))
                    throw new InvalidDataException("SHA-256 انتشار sing-box معتبر نیست.");

                LogReceived?.Invoke($"دریافت موتور رسمی sing-box {tag}…");
                var archiveBytes = await DownloadBytesAsync(uri, MaxRuntimeArchiveBytes, cancellationToken);
                var actualHash = Convert.ToHexString(SHA256.HashData(archiveBytes));
                if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("بررسی SHA-256 بسته sing-box ناموفق بود.");

                var stage = Path.Combine(runtimeRoot, "stage-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                try
                {
                    using (var archive = new ZipArchive(new MemoryStream(archiveBytes), ZipArchiveMode.Read))
                    {
                        var entry = archive.Entries.FirstOrDefault(item =>
                            item.Name.Equals("sing-box.exe", StringComparison.OrdinalIgnoreCase));
                        if (entry is null || entry.Length <= 0 || entry.Length > 80L * 1024 * 1024)
                            throw new InvalidDataException("فایل sing-box.exe در بسته رسمی پیدا نشد.");
                        await using (var input = entry.Open())
                        await using (var output = new FileStream(
                            Path.Combine(stage, "sing-box.exe"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            await input.CopyToAsync(output, cancellationToken);

                        var license = archive.Entries.FirstOrDefault(item =>
                            item.Name.Equals("LICENSE", StringComparison.OrdinalIgnoreCase) ||
                            item.Name.Equals("LICENSE.txt", StringComparison.OrdinalIgnoreCase));
                        if (license is not null)
                        {
                            await using var input = license.Open();
                            await using var output = new FileStream(
                                Path.Combine(stage, "sing-box-LICENSE.txt"), FileMode.Create, FileAccess.Write, FileShare.None);
                            await input.CopyToAsync(output, cancellationToken);
                        }
                    }

                    LogReceived?.Invoke("دریافت درایور رسمی Wintun برای رابط TUN ویندوز…");
                    var wintunBytes = await DownloadVerifiedWintunAsync(cancellationToken);

                    using (var archive = new ZipArchive(new MemoryStream(wintunBytes), ZipArchiveMode.Read))
                    {
                        var entry = archive.Entries.FirstOrDefault(item =>
                            item.FullName.Replace('\\', '/').Equals("wintun/bin/amd64/wintun.dll",
                                StringComparison.OrdinalIgnoreCase));
                        if (entry is null || entry.Length <= 0 || entry.Length > 2L * 1024 * 1024)
                            throw new InvalidDataException("فایل ۶۴ بیتی Wintun در بسته رسمی پیدا نشد.");
                        await using (var input = entry.Open())
                        await using (var output = new FileStream(
                            Path.Combine(stage, "wintun.dll"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            await input.CopyToAsync(output, cancellationToken);

                        var license = archive.Entries.FirstOrDefault(item =>
                            item.Name.Equals("LICENSE.txt", StringComparison.OrdinalIgnoreCase));
                        if (license is not null)
                        {
                            await using var input = license.Open();
                            await using var output = new FileStream(
                                Path.Combine(stage, "Wintun-LICENSE.txt"), FileMode.Create, FileAccess.Write, FileShare.None);
                            await input.CopyToAsync(output, cancellationToken);
                        }
                    }

                    var stagedExe = Path.Combine(stage, "sing-box.exe");
                    var stagedWintun = Path.Combine(stage, "wintun.dll");
                    var validation = await RunProcessCaptureAsync(
                        stagedExe, ["version"], stage, TimeSpan.FromSeconds(10), cancellationToken);
                    if (validation.ExitCode != 0 || !validation.Output.Contains("sing-box", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("اجرایی sing-box پس از استخراج معتبر نیست.");

                    File.Copy(stagedExe, currentExe, overwrite: true);
                    File.Copy(stagedWintun, currentWintun, overwrite: true);
                    await File.WriteAllTextAsync(versionFile, tag, cancellationToken);
                    return currentExe;
                }
                finally
                {
                    try { Directory.Delete(stage, recursive: true); } catch { }
                }
            }
        }
        finally
        {
            _runtimeGate.Release();
        }
    }

    private static async Task<byte[]> DownloadVerifiedWintunAsync(CancellationToken cancellationToken)
    {
        var failures = new List<string>();
        foreach (var source in WintunUrls)
        {
            try
            {
                var bytes = await DownloadBytesAsync(source, MaxWintunArchiveBytes, cancellationToken);
                var hash = Convert.ToHexString(SHA256.HashData(bytes));
                if (hash.Equals(WintunSha256, StringComparison.OrdinalIgnoreCase))
                    return bytes;
                failures.Add($"{source.Host}: SHA-256 mismatch");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures.Add($"{source.Host}: {Limit(ex.Message, 120)}");
            }
        }

        throw new HttpRequestException(
            "دانلود معتبر درایور Wintun از هیچ‌یک از مسیرهای رسمی/آینهٔ تأییدشده موفق نشد. " +
            string.Join(" | ", failures));
    }

    private static async Task<byte[]> DownloadVerifiedWintunAsync(CancellationToken cancellationToken)
    {
        var failures = new List<string>();
        foreach (var source in WintunUrls)
        {
            try
            {
                var bytes = await DownloadBytesAsync(source, MaxWintunArchiveBytes, cancellationToken);
                var hash = Convert.ToHexString(SHA256.HashData(bytes));
                if (hash.Equals(WintunSha256, StringComparison.OrdinalIgnoreCase))
                    return bytes;
                failures.Add($"{source.Host}: SHA-256 mismatch");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures.Add($"{source.Host}: {Limit(ex.Message, 120)}");
            }
        }

        throw new HttpRequestException(
            "دانلود معتبر درایور Wintun از هیچ‌یک از مسیرهای رسمی/آینهٔ تأییدشده موفق نشد. " +
            string.Join(" | ", failures));
    }

    private static async Task<byte[]> DownloadBytesAsync(
        Uri uri, long maximumBytes, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd("*/*");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && (length <= 0 || length > maximumBytes))
            throw new InvalidDataException("حجم فایل دریافت‌شده خارج از محدوده مجاز است.");

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await input.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
        {
            if (output.Length + read > maximumBytes)
                throw new InvalidDataException("حجم فایل دریافت‌شده بیش از حد مجاز است.");
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
        return output.ToArray();
    }

    public async Task<IReadOnlyList<VpnServer>> ValidateManyAsync(
        IEnumerable<VpnServer> source,
        int maxConcurrency = 5,
        TimeSpan? perServerTimeout = null,
        Action<int, int, VpnServer>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var executable = await EnsureRuntimeAsync(cancellationToken);
        var servers = source.Take(48).ToArray();
        if (servers.Length == 0) return Array.Empty<VpnServer>();

        var timeout = perServerTimeout ?? TimeSpan.FromSeconds(9);
        using var gate = new SemaphoreSlim(Math.Clamp(maxConcurrency, 1, 8));
        var completed = 0;

        var tasks = servers.Select(async server =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                server.IsReachable = false;
                server.ProbeStatus = "در حال تست اتصال از داخل پراکسی…";
                try
                {
                    var latency = await ProbeServerAsync(executable, server, timeout, cancellationToken);
                    server.MeasuredLatencyMs = latency;
                    server.IsReachable = latency.HasValue;
                    server.ProbeStatus = latency.HasValue
                        ? "دسترسی HTTPS از داخل پراکسی تأیید شد"
                        : "آزمون اینترنت واقعی ناموفق";
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    server.MeasuredLatencyMs = null;
                    server.IsReachable = false;
                    server.ProbeStatus = "آزمون ناموفق: " + Limit(ex.Message, 70);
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
        return servers.Where(server => server.IsReachable)
            .OrderBy(server => server.MeasuredLatencyMs ?? int.MaxValue)
            .ToArray();
    }

    public async Task ValidateProfileConfigurationAsync(
        VpnServer server, bool tunMode, CancellationToken cancellationToken = default)
    {
        var executable = await EnsureRuntimeAsync(cancellationToken);
        var session = CreateSessionDirectory("ConfigChecks");
        var configPath = Path.Combine(session, "config.json");
        var config = tunMode
            ? SingBoxConfigBuilder.Build(server, tun: true)
            : SingBoxConfigBuilder.Build(server, tun: false, mixedPort: GetFreePort());

        try
        {
            await File.WriteAllTextAsync(configPath, config, new UTF8Encoding(false), cancellationToken);
            await CheckConfigAsync(executable, configPath, session, cancellationToken);
        }
        finally
        {
            try { if (Directory.Exists(session)) Directory.Delete(session, recursive: true); }
            catch { }
        }
    }

    private async Task<int?> ProbeServerAsync(
        string executable, VpnServer server, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var port = GetFreePort();
        var session = CreateSessionDirectory("Probe");
        var configPath = Path.Combine(session, "config.json");
        await File.WriteAllTextAsync(
            configPath, SingBoxConfigBuilder.Build(server, tun: false, mixedPort: port),
            new UTF8Encoding(false), cancellationToken);

        try
        {
            await CheckConfigAsync(executable, configPath, session, cancellationToken);
            var startInfo = CreateStartInfo(executable, session, configPath);
            using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            var output = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lock (output) output.AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lock (output) output.AppendLine(e.Data); };

            cancellationToken.ThrowIfCancellationRequested();
            if (!process.Start()) return null;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var probeTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            probeTimeout.CancelAfter(timeout);
            try
            {
                await WaitForListenerAsync(process, port, probeTimeout.Token);
                using var handler = new HttpClientHandler
                {
                    UseProxy = true,
                    Proxy = new WebProxy($"http://127.0.0.1:{port}", bypassOnLocal: false),
                    UseDefaultCredentials = false
                };
                using var client = new HttpClient(handler) { Timeout = timeout };
                var timer = Stopwatch.StartNew();
                using var response = await client.GetAsync(
                    "https://www.cloudflare.com/cdn-cgi/trace",
                    HttpCompletionOption.ResponseHeadersRead, probeTimeout.Token);
                if (!response.IsSuccessStatusCode) return null;
                timer.Stop();
                return (int)Math.Clamp(timer.ElapsedMilliseconds, 1, int.MaxValue);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return null;
            }
            finally
            {
                await StopChildProcessAsync(process);
            }
        }
        finally
        {
            try { Directory.Delete(session, recursive: true); } catch { }
        }
    }

    public async Task ConnectAsync(
        VpnServer server,
        TimeSpan? connectionTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _connectionGate.WaitAsync(cancellationToken);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _connectCancellation = linked;
        var token = linked.Token;

        try
        {
            if (IsRunning) throw new InvalidOperationException("یک اتصال VPN از قبل فعال است.");
            var executable = await EnsureRuntimeAsync(token);
            var baselinePublicIp = await TryGetPublicIpAsync(token);
            _sessionDirectory = CreateSessionDirectory("Sessions");
            var configPath = Path.Combine(_sessionDirectory, "config.json");
            await File.WriteAllTextAsync(
                configPath, SingBoxConfigBuilder.Build(server, tun: true),
                new UTF8Encoding(false), token);
            await CheckConfigAsync(executable, configPath, _sessionDirectory, token);

            var process = new Process
            {
                StartInfo = CreateStartInfo(executable, _sessionDirectory, configPath, hiddenConsole: true),
                EnableRaisingEvents = true
            };
            process.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) LogReceived?.Invoke(e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) LogReceived?.Invoke(e.Data);
            };
            process.Exited += (_, _) =>
            {
                ConnectionStateChanged?.Invoke(false);
                LogReceived?.Invoke("فرایند sing-box متوقف شد.");
                CleanupSession();
            };

            _process = process;
            if (!process.Start())
                throw new InvalidOperationException("اجرای sing-box ناموفق بود.");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            var timeout = connectionTimeout ?? TimeSpan.FromSeconds(25);
            using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            connectTimeout.CancelAfter(timeout);
            try
            {
                await VerifySystemTunnelAsync(baselinePublicIp, connectTimeout.Token);
                ConnectionStateChanged?.Invoke(true);
                LogReceived?.Invoke($"تونل برقرار شد؛ سرور {server.Name} و دسترسی HTTPS تأیید شدند.");
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                await StopProcessAsync();
                throw new TimeoutException($"اتصال در مهلت {timeout.TotalSeconds:0} ثانیه تأیید نشد.");
            }
            catch
            {
                await StopProcessAsync();
                throw;
            }
        }
        catch
        {
            if (_process is not null) await StopProcessAsync();
            else CleanupSession();
            throw;
        }
        finally
        {
            if (ReferenceEquals(_connectCancellation, linked))
                _connectCancellation = null;
            _connectionGate.Release();
        }
    }

    private static async Task<string?> TryGetPublicIpAsync(CancellationToken cancellationToken)
    {
        using var handler = new HttpClientHandler { UseProxy = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        try
        {
            var value = (await client.GetStringAsync("https://api.ipify.org", cancellationToken)).Trim();
            return IPAddress.TryParse(value, out _) ? value : null;
        }
        catch { return null; }
    }

    private static async Task VerifySystemTunnelAsync(
        string? baselinePublicIp, CancellationToken cancellationToken)
    {
        var endpoints = new[]
        {
            "https://api.ipify.org",
            "https://www.cloudflare.com/cdn-cgi/trace",
            "https://www.microsoft.com/favicon.ico"
        };
        Exception? lastError = null;
        var timer = Stopwatch.StartNew();

        while (timer.Elapsed < TimeSpan.FromSeconds(23))
        {
            foreach (var endpoint in endpoints)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var handler = new HttpClientHandler { UseProxy = false };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                try
                {
                    using var response = await client.GetAsync(
                        endpoint, HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token);
                    if (!response.IsSuccessStatusCode)
                    {
                        lastError = new HttpRequestException($"HTTP {(int)response.StatusCode}");
                        continue;
                    }

                    string? observedIp = null;
                    if (endpoint.EndsWith("api.ipify.org", StringComparison.OrdinalIgnoreCase))
                    {
                        var value = (await response.Content.ReadAsStringAsync(requestTimeout.Token)).Trim();
                        if (IPAddress.TryParse(value, out _)) observedIp = value;
                    }
                    else if (endpoint.Contains("cloudflare.com/cdn-cgi/trace", StringComparison.OrdinalIgnoreCase))
                    {
                        var trace = await response.Content.ReadAsStringAsync(requestTimeout.Token);
                        var ipLine = trace.Split('\n').FirstOrDefault(line => line.StartsWith("ip=", StringComparison.Ordinal));
                        var value = ipLine is null ? "" : ipLine[3..].Trim();
                        if (IPAddress.TryParse(value, out _)) observedIp = value;
                    }
                    else if (string.IsNullOrWhiteSpace(baselinePublicIp))
                    {
                        // If IP-discovery endpoints are both unavailable, one third-party
                        // HTTPS success is the final fallback. Full TUN routing is configured
                        // with auto_route + strict_route and the per-profile proxy test passed.
                        return;
                    }

                    if (observedIp is not null)
                    {
                        if (string.IsNullOrWhiteSpace(baselinePublicIp) ||
                            !observedIp.Equals(baselinePublicIp, StringComparison.OrdinalIgnoreCase))
                            return;

                        lastError = new InvalidOperationException(
                            "نشانی IP عمومی پس از اتصال تغییر نکرد؛ تونل هنوز مسیر پیش‌فرض را نگرفته است.");
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    lastError = new TimeoutException("پاسخ HTTPS در مهلت کوتاه دریافت نشد.");
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            await Task.Delay(400, cancellationToken);
        }

        throw new InvalidOperationException(
            "موتور اجرا شد، اما تونل کامل و مسیر اینترنت آن تأیید نشد. " +
            (lastError is null ? "" : Limit(lastError.Message, 180)));
    }

    private static async Task CheckConfigAsync(
        string executable, string configPath, string workingDirectory, CancellationToken cancellationToken)
    {
        var result = await RunProcessCaptureAsync(
            executable, ["check", "-c", configPath], workingDirectory,
            TimeSpan.FromSeconds(10), cancellationToken);
        if (result.ExitCode != 0)
            throw new InvalidDataException("پیکربندی توسط sing-box رد شد: " + Limit(result.Output, 500));
    }

    private static ProcessStartInfo CreateStartInfo(
        string executable, string workingDirectory, string configPath, bool hiddenConsole = false)
    {
        var start = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = !hiddenConsole,
            WindowStyle = hiddenConsole ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("run");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(configPath);
        return start;
    }

    private static async Task WaitForListenerAsync(Process process, int port, CancellationToken cancellationToken)
    {
        var started = Stopwatch.StartNew();
        while (started.Elapsed < TimeSpan.FromSeconds(3))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited)
                throw new InvalidOperationException("sing-box پیش از بازکردن درگاه محلی متوقف شد.");
            using var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
                return;
            }
            catch (SocketException) { }
            await Task.Delay(100, cancellationToken);
        }
        throw new TimeoutException("درگاه آزمایش محلی sing-box در دسترس قرار نگرفت.");
    }

    private static async Task StopChildProcessAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        catch { }
    }

    public async Task DisconnectAsync()
    {
        try { _connectCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }

        await _connectionGate.WaitAsync();
        try
        {
            await StopProcessAsync();
            ConnectionStateChanged?.Invoke(false);
        }
        finally
        {
            _connectionGate.Release();
        }
    }

    private const uint CtrlBreakEvent = 1;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GenerateConsoleCtrlEvent(uint controlEvent, uint processGroupId);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(ConsoleControlHandler? handler, bool add);

    private static bool RequestGracefulStop(Process process)
    {
        var handlerRegistered = false;
        var attached = false;
        try
        {
            handlerRegistered = SetConsoleCtrlHandler(IgnoreConsoleControl, true);
            if (!handlerRegistered) return false;

            if (!AttachConsole((uint)process.Id)) return false;
            attached = true;

            // The dedicated hidden console belongs to this sing-box process.
            // The GUI host temporarily ignores the same event so only the child
            // performs its normal interrupt/shutdown path.
            return GenerateConsoleCtrlEvent(CtrlBreakEvent, 0);
        }
        catch { return false; }
        finally
        {
            if (attached) FreeConsole();
            if (handlerRegistered) SetConsoleCtrlHandler(IgnoreConsoleControl, false);
        }
    }

    private async Task StopProcessAsync()
    {
        var process = _process;
        _process = null;
        if (process is not null)
        {
            try
            {
                if (!process.HasExited)
                {
                    var graceful = RequestGracefulStop(process);
                    if (graceful)
                    {
                        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6)); }
                        catch (TimeoutException) { }
                    }

                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    }
                }
            }
            catch
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            }
            finally
            {
                process.Dispose();
            }
        }
        CleanupSession();
    }

    private static async Task<(int ExitCode, string Output)> RunProcessCaptureAsync(
        string fileName, IReadOnlyList<string> arguments, string workingDirectory,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        var output = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lock (output) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lock (output) output.AppendLine(e.Data); };
        if (!process.Start()) throw new InvalidOperationException("اجرای فرمان sing-box ناموفق بود.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch
        {
            await StopChildProcessAsync(process);
            throw;
        }
        lock (output) return (process.ExitCode, output.ToString());
    }

    private static string CreateSessionDirectory(string category)
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaahatVPN", category);
        Directory.CreateDirectory(root);
        var session = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(session);
        return session;
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private void CleanupSession()
    {
        if (string.IsNullOrWhiteSpace(_sessionDirectory)) return;
        try { if (Directory.Exists(_sessionDirectory)) Directory.Delete(_sessionDirectory, recursive: true); }
        catch { }
        _sessionDirectory = null;
    }

    private static string Limit(string value, int maximum)
        => value.Length <= maximum ? value : value[..maximum] + "…";

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        await DisconnectAsync();
        _disposed = true;
        _runtimeGate.Dispose();
        _connectionGate.Dispose();
    }
}

public static class SingBoxConfigBuilder
{
    public static string Build(VpnServer server, bool tun, int mixedPort = 0)
    {
        var outbound = (JsonObject)server.Outbound.DeepClone();
        outbound["tag"] = "proxy";

        JsonObject inbound;
        if (tun)
        {
            inbound = new JsonObject
            {
                ["type"] = "tun",
                ["tag"] = "tun-in",
                ["interface_name"] = "RaahatVPN",
                ["address"] = new JsonArray("172.19.0.1/30", "fdfe:dcba:9876::1/126"),
                ["mtu"] = 1400,
                ["auto_route"] = true,
                ["strict_route"] = true,
                ["stack"] = "system",
                ["route_exclude_address"] = new JsonArray(
                    "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16",
                    "fc00::/7", "fe80::/10")
            };
        }
        else
        {
            if (mixedPort is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(mixedPort));
            inbound = new JsonObject
            {
                ["type"] = "mixed",
                ["tag"] = "probe-in",
                ["listen"] = "127.0.0.1",
                ["listen_port"] = mixedPort
            };
        }

        var config = new JsonObject
        {
            ["log"] = new JsonObject { ["level"] = "warn", ["timestamp"] = true },
            ["dns"] = new JsonObject
            {
                ["servers"] = new JsonArray
                {
                    new JsonObject { ["type"] = "udp", ["tag"] = "dns-direct", ["server"] = "1.1.1.1" }
                },
                ["final"] = "dns-direct",
                ["strategy"] = "ipv4_only"
            },
            ["inbounds"] = new JsonArray(inbound),
            ["outbounds"] = new JsonArray(
                outbound,
                new JsonObject { ["type"] = "direct", ["tag"] = "direct" }),
            ["route"] = new JsonObject
            {
                ["auto_detect_interface"] = true,
                ["final"] = "proxy",
                ["rules"] = new JsonArray(
                    new JsonObject { ["protocol"] = new JsonArray("dns"), ["action"] = "hijack-dns" },
                    new JsonObject { ["action"] = "sniff" })
            }
        };

        return config.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
