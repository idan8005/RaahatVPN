using System.IO.Compression;
using System.Text;

namespace RaahatVPN.Services;

/// <summary>
/// Creates a support archive with application logs and basic system metadata.
/// It deliberately excludes server profiles, configuration files and subscription URLs.
/// </summary>
public static class DiagnosticsService
{
    public static string CreatePackage()
    {
        var timestamp = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss");
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RaahatVPN-Diagnostics");
        Directory.CreateDirectory(folder);

        var destination = Path.Combine(folder, $"RaahatVPN-Diagnostics-{timestamp}.zip");
        using (var archive = ZipFile.Open(destination, ZipArchiveMode.Create))
        {
            if (File.Exists(RaahatVPN.StartupLog.LogPath))
                archive.CreateEntryFromFile(RaahatVPN.StartupLog.LogPath, "startup.log", CompressionLevel.Optimal);

            var previousLogPath = Path.ChangeExtension(RaahatVPN.StartupLog.LogPath, ".previous.log");
            if (File.Exists(previousLogPath))
                archive.CreateEntryFromFile(previousLogPath, "startup.previous.log", CompressionLevel.Optimal);

            var info = archive.CreateEntry("system-info.txt", CompressionLevel.Optimal);
            using var stream = info.Open();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.WriteLine($"Application: Raahat VPN {typeof(DiagnosticsService).Assembly.GetName().Version}");
            writer.WriteLine($"Generated UTC: {DateTimeOffset.UtcNow:O}");
            writer.WriteLine($"OS: {Environment.OSVersion}");
            writer.WriteLine($"64-bit OS: {Environment.Is64BitOperatingSystem}");
            writer.WriteLine($"64-bit process: {Environment.Is64BitProcess}");
        }

        return destination;
    }
}
