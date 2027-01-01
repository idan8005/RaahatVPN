using System.IO.Compression;
using System.Text;
using RaahatVPN.Application.Abstractions;
namespace RaahatVPN.Infrastructure.Diagnostics;
public sealed class DiagnosticsService:IDiagnosticsExporter
{
    private readonly IAppPaths _paths;private readonly IAppLogger _logger;private readonly IResourceMonitor _resources;
    public DiagnosticsService(IAppPaths paths,IAppLogger logger,IResourceMonitor resources){_paths=paths;_logger=logger;_resources=resources;}
    public string CreatePackage()
    {
        Directory.CreateDirectory(_paths.DiagnosticsDirectory);var file=$"RaahatVPN-Diagnostics-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.zip";
        var target=_paths.GetSafePath(Path.Combine("Diagnostics",file));var metrics=_resources.Capture();
        using(var archive=ZipFile.Open(target,ZipArchiveMode.Create))
        {
            Add(archive,_logger.LogPath,"app.log");for(var i=1;i<=3;i++)Add(archive,_logger.LogPath+"."+i,$"app.log.{i}");
            Add(archive,Path.Combine(_paths.LogsDirectory,"startup.log"),"startup.log");
            var entry=archive.CreateEntry("system-info.txt",CompressionLevel.Optimal);using var stream=entry.Open();using var writer=new StreamWriter(stream,new UTF8Encoding(false));
            writer.WriteLine($"Application: Raahat VPN {typeof(DiagnosticsService).Assembly.GetName().Version}");
            writer.WriteLine($"Generated UTC: {DateTimeOffset.UtcNow:O}");writer.WriteLine($"OS: {Environment.OSVersion}");
            writer.WriteLine($"Portable mode: {_paths.IsPortable}");writer.WriteLine($"CPU: {metrics.CpuPercent:F1}%");
            writer.WriteLine($"Memory MB: {metrics.WorkingSetMegabytes:F1}");writer.WriteLine($"Handles: {metrics.HandleCount}");
            writer.WriteLine($"Threads: {metrics.ThreadCount}");writer.WriteLine($"Uptime: {metrics.ProcessUptime}");
            writer.WriteLine($"On battery: {metrics.IsOnBattery}");writer.WriteLine($"Power saver: {metrics.IsPowerSaving}");
        }
        _logger.Write("Sanitized diagnostics archive created; settings, profiles and subscription URLs excluded.");return target;
    }
    private static void Add(ZipArchive a,string path,string name){if(File.Exists(path))a.CreateEntryFromFile(path,name,CompressionLevel.Optimal);}
}