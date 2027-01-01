using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RaahatVPN.Application.Abstractions;
using RaahatVPN.Infrastructure.Storage;

namespace RaahatVPN.Services;

public sealed class UpdateService : IUpdateService
{
    private readonly IAppPaths _paths;
    public UpdateService(IAppPaths? paths = null) => _paths = paths ?? new AppPaths();
    private static readonly string CurrentVersion =
        typeof(UpdateService).Assembly.GetName().Version?.ToString(3) ?? "0.2.0";
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RaahatVPN-Updater/0.2.0");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    public async Task<UpdateInfo?> CheckAsync(string repository, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeRepository(repository);
        var api = new Uri($"https://api.github.com/repos/{normalized}/releases/latest?refresh={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
        using var request = new HttpRequestMessage(HttpMethod.Get, api);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException(
                "هنوز نسخهٔ قابل نصب در بخش انتشارهای رسمی آماده نشده است. کمی بعد دوباره بررسی کنید؛ نسخه‌های جدید به‌صورت خودکار در همین بخش منتشر می‌شوند.");
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = json.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
        if (string.IsNullOrWhiteSpace(tag)) return null;

        var versionText = tag.TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out var remoteVersion) ||
            !Version.TryParse(CurrentVersion, out var currentVersion))
            throw new InvalidDataException("شماره نسخهٔ انتشار GitHub معتبر نیست.");
        if (remoteVersion <= currentVersion) return null;

        var assets = root.TryGetProperty("assets", out var assetElement) &&
                     assetElement.ValueKind == JsonValueKind.Array
            ? assetElement.EnumerateArray().ToArray()
            : Array.Empty<JsonElement>();

        string? installerUrl = null;
        string? checksumUrl = null;
        foreach (var asset in assets)
        {
            var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
            var url = asset.TryGetProperty("browser_download_url", out var urlElement) ? urlElement.GetString() : null;
            if (string.Equals(name, "RaahatVPN-Setup.exe", StringComparison.OrdinalIgnoreCase)) installerUrl = url;
            if (string.Equals(name, "RaahatVPN-Setup.exe.sha256", StringComparison.OrdinalIgnoreCase)) checksumUrl = url;
        }

        if (installerUrl is null || checksumUrl is null)
            throw new InvalidDataException("فایل نصب‌کننده یا فایل بررسی سلامت در انتشار رسمی موجود نیست.");
        EnsureReleaseAssetUrl(installerUrl, normalized);
        EnsureReleaseAssetUrl(checksumUrl, normalized);
        return new UpdateInfo(versionText, installerUrl, checksumUrl, normalized);
    }

    public async Task<string> DownloadAndVerifyAsync(
        UpdateInfo update,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using var checksumResponse = await Http.GetAsync(update.ChecksumUrl, cancellationToken);
        checksumResponse.EnsureSuccessStatusCode();
        var checksumText = await checksumResponse.Content.ReadAsStringAsync(cancellationToken);
        var expectedHash = checksumText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (expectedHash is null || expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit))
            throw new InvalidDataException("مقدار SHA-256 در فایل انتشار معتبر نیست.");

        using var response = await Http.GetAsync(
            update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        const long maximumBytes = 180L * 1024 * 1024;
        if (response.Content.Headers.ContentLength is long length && (length <= 0 || length > maximumBytes))
            throw new InvalidDataException("حجم نصب‌کننده خارج از محدودهٔ مجاز است.");

        var folder = _paths.UpdatesDirectory;
        Directory.CreateDirectory(folder);
        var destination = Path.Combine(folder, $"RaahatVPN-{update.Version}-Setup.exe");
        var partial = destination + ".part";
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using (var output = new FileStream(
            partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
            {
                total += read;
                if (total > maximumBytes)
                    throw new InvalidDataException("حجم نصب‌کننده بیش از حد مجاز است.");
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                if (response.Content.Headers.ContentLength is long expectedLength && expectedLength > 0)
                    progress?.Report((int)Math.Clamp(total * 100 / expectedLength, 0, 100));
            }
        }

        await using var file = File.OpenRead(partial);
        var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
        if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(partial); } catch { }
            throw new InvalidDataException("بررسی SHA-256 نصب‌کننده ناموفق بود؛ فایل اجرا نشد.");
        }
        File.Move(partial, destination, overwrite: true);
        return destination;
    }

    public static void ScheduleInstallerAfterExit(string installerPath, int processId, string installDirectory)
    {
        if (!File.Exists(installerPath))
            throw new FileNotFoundException("فایل نصب‌کننده پیدا نشد.", installerPath);
        if (processId <= 0) throw new ArgumentOutOfRangeException(nameof(processId));

        var fullInstallerPath = Path.GetFullPath(installerPath);
        var fullInstallDirectory = Path.GetFullPath(installDirectory);
        var installerBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(fullInstallerPath));
        var directoryBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(fullInstallDirectory));
        var processText = processId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var script =
            "$installer = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" + installerBase64 + "')); " +
            "$installDir = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" + directoryBase64 + "')); " +
            "Wait-Process -Id " + processText + " -ErrorAction SilentlyContinue; " +
            "$backup = Join-Path $env:TEMP ('RaahatVPN-Rollback-' + [guid]::NewGuid().ToString('N')); " +
            "New-Item -ItemType Directory -Force -Path $backup | Out-Null; " +
            "Copy-Item -Path (Join-Path $installDir '*') -Destination $backup -Recurse -Force; " +
            "$result = Start-Process -FilePath $installer -Verb RunAs -Wait -PassThru; " +
            "if ($result.ExitCode -ne 0) { " +
            "Get-ChildItem -LiteralPath $installDir -Force | Remove-Item -Recurse -Force; " +
            "Copy-Item -Path (Join-Path $backup '*') -Destination $installDir -Recurse -Force; " +
            "exit $result.ExitCode }; " +
            "Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction SilentlyContinue";
        var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        _ = Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encodedCommand}",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(fullInstallerPath)!
        }) ?? throw new InvalidOperationException("فرایند راه‌انداز نصب‌کننده اجرا نشد.");
    }

    public static string NormalizeRepository(string repository)
    {
        var value = repository.Trim().Trim('/');
        var parts = value.Split('/');
        if (parts.Length != 2 || parts.Any(p => p.Length == 0 || p == "." || p == ".." ||
            p.StartsWith('.') || p.EndsWith('.') ||
            p.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.'))))
            throw new ArgumentException("نام مخزن باید به شکل owner/repository باشد.");
        return string.Join('/', parts);
    }

    private static void EnsureReleaseAssetUrl(string url, string repository)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            !uri.AbsolutePath.StartsWith($"/{repository}/releases/download/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("آدرس فایل انتشار خارج از مخزن تعیین‌شده است.");
    }
}

