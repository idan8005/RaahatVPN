using System.Diagnostics;
using System.Net;
using System.Text;
using System.Net.Http;
using RaahatVPN.Models;

namespace RaahatVPN.Services;

public sealed class OpenVpnService : IAsyncDisposable
{
    private static readonly HashSet<string> AllowedDirectives = new(StringComparer.OrdinalIgnoreCase)
    {
        "remote-cert-tls", "verify-x509-name", "cipher", "data-ciphers", "auth",
        "tls-version-min", "tls-cipher", "tls-ciphersuites", "key-direction",
        "auth-retry", "connect-retry", "connect-timeout", "resolv-retry", "nobind",
        "persist-key", "persist-tun", "tun-mtu", "mssfix", "verb", "auth-nocache",
        "explicit-exit-notify", "reneg-sec", "remote-random-hostname"
    };

    private static readonly HashSet<string> AllowedInlineBlocks = new(StringComparer.OrdinalIgnoreCase)
        { "ca", "tls-auth", "tls-crypt", "cert", "key", "dh" };

    // Direct requests ensure this check follows the system VPN route, not a browser proxy.
    private static readonly HttpClient TunnelProbeClient = new(new HttpClientHandler { UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    private Process? _process;
    private string? _sessionDirectory;
    private TaskCompletionSource<bool>? _connected;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsRunning => _process is { HasExited: false };
    public event Action<string>? LogReceived;
    public event Action<bool>? ConnectionStateChanged;

    public static string? FindOpenVpn()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenVPN", "bin", "openvpn.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "OpenVPN", "bin", "openvpn.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static async Task<int> InstallWithWingetAsync(CancellationToken cancellationToken = default)
    {
        var start = new ProcessStartInfo
        {
            FileName = "winget.exe",
            UseShellExecute = false,
            CreateNoWindow = false
        };
        start.ArgumentList.Add("install");
        start.ArgumentList.Add("--id");
        start.ArgumentList.Add("OpenVPNTechnologies.OpenVPN");
        start.ArgumentList.Add("--exact");
        start.ArgumentList.Add("--accept-source-agreements");
        start.ArgumentList.Add("--accept-package-agreements");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("اجرای winget ممکن نشد.");
        await process.WaitForExitAsync(cancellationToken);
        return process.ExitCode;
    }

    public async Task ConnectAsync(VpnServer server, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (IsRunning) throw new InvalidOperationException("یک اتصال VPN از قبل فعال است.");
            if (_process is not null) await StopProcessAsync();
            var executable = FindOpenVpn();
            if (executable is null || !Path.GetFileName(executable).Equals("openvpn.exe", StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException("OpenVPN Community پیدا نشد. از بخش تنظیمات آن را نصب کنید.");

            var sessionRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RaahatVPN", "Sessions");
            Directory.CreateDirectory(sessionRoot);
            _sessionDirectory = Path.Combine(sessionRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_sessionDirectory);
            var configPath = Path.Combine(_sessionDirectory, "session.ovpn");
            var authPath = Path.Combine(_sessionDirectory, "auth.txt");

            // VPN Gate's public OpenVPN service uses the documented generic credentials.
            // They are written only to a short-lived local file, never to application settings.
            await File.WriteAllTextAsync(authPath, "vpn\nvpn\n", new UTF8Encoding(false), cancellationToken);
            var profile = BuildSafeProfile(server, authPath);
            await File.WriteAllTextAsync(configPath, profile, new UTF8Encoding(false), cancellationToken);

            _connected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var start = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = _sessionDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("--config");
            start.ArgumentList.Add(configPath);
            start.ArgumentList.Add("--auth-nocache");
            start.ArgumentList.Add("--verb");
            start.ArgumentList.Add("3");
            _process = new Process { StartInfo = start, EnableRaisingEvents = true };
            _process.OutputDataReceived += OnOutput;
            _process.ErrorDataReceived += OnOutput;
            _process.Exited += (_, _) =>
            {
                if (_connected?.Task.IsCompleted == false)
                    _connected.TrySetException(new InvalidOperationException("OpenVPN پیش از تکمیل اتصال بسته شد."));
                ConnectionStateChanged?.Invoke(false);
                CleanupSession();
            };

            if (!_process.Start()) throw new InvalidOperationException("اجرای OpenVPN ناموفق بود.");
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
            LogReceived?.Invoke($"در حال اتصال به {server.Country} — {server.IpAddress}:{server.Port} ({server.Protocol.ToUpperInvariant()})");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            try
            {
                await _connected.Task.WaitAsync(timeout.Token);
                LogReceived?.Invoke("تونل برقرار شد؛ در حال بررسی دسترسی واقعی به اینترنت…");
                await VerifyTunnelInternetAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                await StopProcessAsync();
                throw new TimeoutException("در ۴۵ ثانیه اتصال برقرار نشد. سرور دیگری را امتحان کنید.");
            }
            catch
            {
                await StopProcessAsync();
                throw;
            }
            ConnectionStateChanged?.Invoke(true);
        }
        catch
        {
            if (_process is not null) await StopProcessAsync();
            else CleanupSession();
            throw;
        }
        finally { _gate.Release(); }
    }

    private void OnOutput(object sender, DataReceivedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(e.Data)) return;
        var line = e.Data.Trim();
        LogReceived?.Invoke(line);
        if (line.Contains("Initialization Sequence Completed", StringComparison.OrdinalIgnoreCase))
            _connected?.TrySetResult(true);
        if (line.Contains("AUTH_FAILED", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Exiting due to fatal error", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Options error", StringComparison.OrdinalIgnoreCase))
            _connected?.TrySetException(new InvalidOperationException(line));
    }

    private static string BuildSafeProfile(VpnServer server, string authPath)
    {
        if (!IPAddress.TryParse(server.IpAddress, out _)) throw new InvalidDataException("آدرس سرور معتبر نیست.");
        if (server.Port is < 1 or > 65535) throw new InvalidDataException("درگاه سرور معتبر نیست.");
        if (!server.Protocol.StartsWith("tcp", StringComparison.OrdinalIgnoreCase) &&
            !server.Protocol.StartsWith("udp", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("پروتکل سرور پشتیبانی نمی‌شود.");

        string decoded;
        try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(server.ConfigBase64)); }
        catch (FormatException ex) { throw new InvalidDataException("پروفایل سرور خراب است.", ex); }

        var output = new StringBuilder();
        output.AppendLine("client");
        output.AppendLine("dev tun");
        output.AppendLine($"proto {server.Protocol.ToLowerInvariant()}");
        output.AppendLine($"remote {server.IpAddress} {server.Port}");

        bool inBlock = false;
        bool hasCaBlock = false;
        bool hasDns = false;
        string? currentBlock = null;
        foreach (var rawLine in decoded.Replace("\r", "").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            if (line.StartsWith('<') && line.EndsWith('>'))
            {
                var marker = line.Trim('<', '>').Trim();
                if (marker.StartsWith('/'))
                {
                    var closing = marker.TrimStart('/');
                    if (inBlock && string.Equals(closing, currentBlock, StringComparison.OrdinalIgnoreCase))
                    {
                        output.AppendLine($"</{closing}>");
                        inBlock = false;
                        currentBlock = null;
                    }
                    continue;
                }
                if (AllowedInlineBlocks.Contains(marker) && !inBlock)
                {
                    currentBlock = marker;
                    if (marker.Equals("ca", StringComparison.OrdinalIgnoreCase)) hasCaBlock = true;
                    inBlock = true;
                    output.AppendLine($"<{marker}>");
                }
                continue;
            }
            if (inBlock)
            {
                // Certificate/key material is retained verbatim only inside a known OpenVPN inline block.
                output.AppendLine(rawLine);
                continue;
            }

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;

            // Only accept a single valid IPv4 DNS address from a public profile.
            if (parts[0].Equals("dhcp-option", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length == 3 &&
                    parts[1].Equals("DNS", StringComparison.OrdinalIgnoreCase) &&
                    IPAddress.TryParse(parts[2], out var dnsAddress) &&
                    dnsAddress.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                {
                    output.AppendLine($"dhcp-option DNS {dnsAddress}");
                    hasDns = true;
                }
                continue;
            }

            if (AllowedDirectives.Contains(parts[0]))
            {
                if (parts.Any(p => p.Contains('"') || p.Contains('\'') || p.Contains('`'))) continue;
                output.AppendLine(line);
            }
        }
        if (inBlock) throw new InvalidDataException("بخش گواهی در پروفایل سرور ناقص است.");
        if (!hasCaBlock) throw new InvalidDataException("گواهی CA در پروفایل سرور وجود ندارد؛ اتصال برای امنیت متوقف شد.");

        var quotedAuth = authPath.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "", StringComparison.Ordinal);
        output.AppendLine($"auth-user-pass \"{quotedAuth}\"");
        output.AppendLine("auth-nocache");
        output.AppendLine("resolv-retry infinite");
        output.AppendLine("nobind");
        output.AppendLine("persist-key");
        output.AppendLine("persist-tun");
        output.AppendLine("remote-cert-tls server");
        output.AppendLine("redirect-gateway def1");
        if (!hasDns)
        {
            output.AppendLine("dhcp-option DNS 1.1.1.1");
            output.AppendLine("dhcp-option DNS 8.8.8.8");
        }
        output.AppendLine("block-outside-dns");
        output.AppendLine("register-dns");
        output.AppendLine("verb 3");
        return output.ToString();
    }


    private static async Task VerifyTunnelInternetAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(900), cancellationToken);
        var endpoints = new[]
        {
            "https://1.1.1.1/cdn-cgi/trace",
            "https://api.ipify.org",
            "https://www.microsoft.com/favicon.ico"
        };

        foreach (var endpoint in endpoints)
        {
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attempt.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                using var response = await TunnelProbeClient.GetAsync(
                    endpoint, HttpCompletionOption.ResponseHeadersRead, attempt.Token);
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // A failed endpoint is not conclusive; try the next independent HTTPS check.
            }
        }

        throw new InvalidOperationException(
            "تونل VPN ساخته شد، اما دسترسی واقعی به اینترنت از داخل تونل تأیید نشد. " +
            "این سرور را سالم فرض نمی‌کنیم؛ سرور دیگری را امتحان کنید.");
    }

    public async Task DisconnectAsync()
    {
        await _gate.WaitAsync();
        try { await StopProcessAsync(); }
        finally { _gate.Release(); }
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
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
                }
            }
            catch { }
            finally { process.Dispose(); }
        }
        _connected?.TrySetCanceled();
        _connected = null;
        ConnectionStateChanged?.Invoke(false);
        CleanupSession();
    }

    private void CleanupSession()
    {
        var directory = _sessionDirectory;
        _sessionDirectory = null;
        if (directory is null) return;
        try { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
        catch
        {
            try { File.WriteAllText(Path.Combine(directory, "CLEANUP_REQUIRED"), DateTimeOffset.UtcNow.ToString("O")); } catch { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _gate.Dispose();
    }
}
