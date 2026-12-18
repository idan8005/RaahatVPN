using System.Diagnostics;
using System.Net;
using System.Text;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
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
    private CancellationTokenSource? _connectionCancellation;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int? _managementPort;
    private string? _managementPassword;
    private bool _processStarted;
    private bool _disposed;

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

    public async Task ConnectAsync(VpnServer server, TimeSpan? connectionTimeout = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken);
        using var connectCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _connectionCancellation = connectCancellation;
        var connectToken = connectCancellation.Token;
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
            var managementPasswordPath = Path.Combine(_sessionDirectory, "management.pass");
            _managementPort = GetFreeLoopbackPort();
            _managementPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

            // VPN Gate's public OpenVPN service uses the documented generic credentials.
            // They are written only to a short-lived local file, never to application settings.
            await File.WriteAllTextAsync(authPath, "vpn\nvpn\n", new UTF8Encoding(false), connectToken);
            await File.WriteAllTextAsync(managementPasswordPath, _managementPassword + Environment.NewLine,
                new UTF8Encoding(false), connectToken);
            var profile = BuildSafeProfile(server, authPath);
            await File.WriteAllTextAsync(configPath, profile, new UTF8Encoding(false), connectToken);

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
            start.ArgumentList.Add("--management");
            start.ArgumentList.Add("127.0.0.1");
            start.ArgumentList.Add(_managementPort.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            start.ArgumentList.Add(managementPasswordPath);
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
            _processStarted = true;
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
            LogReceived?.Invoke($"در حال اتصال به {server.Country} — {server.IpAddress}:{server.Port} ({server.Protocol.ToUpperInvariant()})");

            using var timeout = new CancellationTokenSource(connectionTimeout ?? TimeSpan.FromSeconds(45));
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(connectToken, timeout.Token);
            try
            {
                await _connected.Task.WaitAsync(attempt.Token);
                LogReceived?.Invoke("تونل برقرار شد؛ در حال بررسی دسترسی واقعی به اینترنت…");
                await VerifyTunnelInternetAsync(connectToken);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !connectToken.IsCancellationRequested)
            {
                await StopProcessAsync();
                throw new TimeoutException($"در {((connectionTimeout ?? TimeSpan.FromSeconds(45)).TotalSeconds):0} ثانیه اتصال برقرار نشد. سرور دیگری را امتحان کنید.");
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
        finally
        {
            if (ReferenceEquals(_connectionCancellation, connectCancellation))
                _connectionCancellation = null;
            _gate.Release();
        }
    }

    public static async Task<int?> ValidateServerAsync(
        VpnServer server,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var executable = FindOpenVpn();
        if (executable is null)
            throw new FileNotFoundException("OpenVPN Community پیدا نشد؛ پیش از بررسی سرورها باید OpenVPN نصب باشد.");

        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaahatVPN", "ServerChecks");
        Directory.CreateDirectory(root);
        var session = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(session);

        var configPath = Path.Combine(session, "check.ovpn");
        var authPath = Path.Combine(session, "auth.txt");
        var passwordPath = Path.Combine(session, "management.pass");
        var managementPort = GetFreeLoopbackPort();
        var managementPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        Process? process = null;
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timer = System.Diagnostics.Stopwatch.StartNew();

        void ObserveLine(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            var line = raw.Trim();
            if (line.Contains("Initialization Sequence Completed", StringComparison.OrdinalIgnoreCase))
                completed.TrySetResult(true);
            else if (line.Contains("AUTH_FAILED", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("Exiting due to fatal error", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("Options error", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("VERIFY ERROR", StringComparison.OrdinalIgnoreCase))
                completed.TrySetResult(false);
        }

        try
        {
            await File.WriteAllTextAsync(authPath, "vpn\\nvpn\\n", new UTF8Encoding(false), cancellationToken);
            await File.WriteAllTextAsync(passwordPath, managementPassword + Environment.NewLine,
                new UTF8Encoding(false), cancellationToken);
            var profile = BuildSafeProfile(server, authPath, probeOnly: true);
            await File.WriteAllTextAsync(configPath, profile, new UTF8Encoding(false), cancellationToken);

            var start = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = session,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("--config");
            start.ArgumentList.Add(configPath);
            start.ArgumentList.Add("--auth-nocache");
            start.ArgumentList.Add("--management");
            start.ArgumentList.Add("127.0.0.1");
            start.ArgumentList.Add(managementPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
            start.ArgumentList.Add(passwordPath);
            start.ArgumentList.Add("--connect-retry-max");
            start.ArgumentList.Add("1");
            start.ArgumentList.Add("--verb");
            start.ArgumentList.Add("3");

            process = new Process { StartInfo = start, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, args) => ObserveLine(args.Data);
            process.ErrorDataReceived += (_, args) => ObserveLine(args.Data);
            process.Exited += (_, _) => completed.TrySetResult(false);

            cancellationToken.ThrowIfCancellationRequested();
            if (!process.Start())
                return null;

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linked.CancelAfter(timeout);
            bool passed;
            try
            {
                passed = await completed.Task.WaitAsync(linked.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                passed = false;
            }

            timer.Stop();
            return passed ? (int)Math.Clamp(timer.ElapsedMilliseconds, 1, int.MaxValue) : null;
        }
        finally
        {
            if (process is not null)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        var stopped = false;
                        for (var retry = 0; retry < 4 && !stopped; retry++)
                        {
                            stopped = await TrySendManagementSignalAsync(
                                managementPort, managementPassword, CancellationToken.None);
                            if (!stopped) await Task.Delay(150);
                        }

                        if (stopped)
                        {
                            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
                            catch (TimeoutException)
                            {
                                if (!process.HasExited) process.Kill(entireProcessTree: true);
                                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
                            }
                        }
                        else
                        {
                            process.Kill(entireProcessTree: true);
                            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
                        }
                    }
                }
                catch
                {
                    try
                    {
                        if (!process.HasExited) process.Kill(entireProcessTree: true);
                        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
                    }
                    catch { }
                }
                finally
                {
                    process.Dispose();
                }
            }

            try { if (Directory.Exists(session)) Directory.Delete(session, recursive: true); }
            catch { }
        }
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

    private static string BuildSafeProfile(VpnServer server, string authPath, bool probeOnly = false)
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
        output.AppendLine(probeOnly ? "dev null" : "dev tun");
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
        if (probeOnly)
        {
            // Validate the TLS/authentication handshake without creating a TUN adapter
            // or changing the Windows routing table/DNS settings.
            output.AppendLine("route-nopull");
        }
        else
        {
            output.AppendLine("redirect-gateway def1");
            if (!hasDns)
            {
                output.AppendLine("dhcp-option DNS 1.1.1.1");
                output.AppendLine("dhcp-option DNS 8.8.8.8");
            }
            output.AppendLine("block-outside-dns");
            output.AppendLine("register-dns");
        }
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
        // Cancel an in-progress connection attempt before waiting for its operation lock.
        try { _connectionCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }

        await _gate.WaitAsync();
        try
        {
            await StopProcessAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private static int GetFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<string?> ReadManagementUntilAsync(
        NetworkStream stream, string expected, CancellationToken cancellationToken)
    {
        var buffer = new byte[512];
        var result = new StringBuilder();
        while (result.Length < 4096)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read <= 0) return null;
            result.Append(Encoding.UTF8.GetString(buffer, 0, read));
            if (result.ToString().Contains(expected, StringComparison.OrdinalIgnoreCase))
                return result.ToString();
        }
        return null;
    }

    private static async Task<bool> TrySendManagementSignalAsync(
        int port, string password, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
            await using var stream = client.GetStream();

            var greeting = await ReadManagementUntilAsync(stream, "ENTER PASSWORD:", timeout.Token);
            if (greeting is null)
                return false;

            await stream.WriteAsync(Encoding.ASCII.GetBytes(password + "\n"), timeout.Token);
            await stream.FlushAsync(timeout.Token);

            var response = await ReadManagementUntilAsync(stream, "SUCCESS", timeout.Token);
            if (response is null || response.Contains("AUTH_FAILED", StringComparison.OrdinalIgnoreCase))
                return false;

            await stream.WriteAsync(Encoding.ASCII.GetBytes("signal SIGTERM\n"), timeout.Token);
            await stream.FlushAsync(timeout.Token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task StopProcessAsync()
    {
        var process = _process;
        if (process is not null)
        {
            try
            {
                if (_processStarted && !process.HasExited)
                {
                    var gracefulStopSent = false;
                    if (_managementPort.HasValue && !string.IsNullOrEmpty(_managementPassword))
                    {
                        // The management socket may need a short moment to start listening.
                        for (var retry = 0; retry < 4 && !gracefulStopSent; retry++)
                        {
                            gracefulStopSent = await TrySendManagementSignalAsync(
                                _managementPort.Value, _managementPassword, CancellationToken.None);
                            if (!gracefulStopSent)
                                await Task.Delay(TimeSpan.FromMilliseconds(180));
                        }
                    }

                    if (gracefulStopSent)
                    {
                        try
                        {
                            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
                        }
                        catch (TimeoutException)
                        {
                            if (!process.HasExited)
                                process.Kill(entireProcessTree: true);
                            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                        }
                    }
                    else
                    {
                        process.Kill(entireProcessTree: true);
                        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
                    }
                }
            }
            catch
            {
                try
                {
                    if (_processStarted && !process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    }
                }
                catch { }
            }
            finally
            {
                process.Dispose();
            }
        }

        _process = null;
        _processStarted = false;
        _managementPort = null;
        _managementPassword = null;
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
        if (_disposed) return;
        await DisconnectAsync();
        _disposed = true;
        _gate.Dispose();
    }
}
