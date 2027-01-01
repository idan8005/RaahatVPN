using RaahatVPN.Application.Abstractions;
namespace RaahatVPN.Infrastructure.Storage;
public sealed class AppPaths:IAppPaths
{
    private static readonly HashSet<string> Allowed=new(StringComparer.OrdinalIgnoreCase){"Logs","Runtime","Cache","Updates","Diagnostics","Sessions","Probe","ConfigChecks","Secrets"};
    public AppPaths(string? applicationDirectory=null,string? localDataDirectory=null)
    {
        ApplicationDirectory=Path.GetFullPath(applicationDirectory??AppContext.BaseDirectory);
        IsPortable=File.Exists(Path.Combine(ApplicationDirectory,"portable.mode"));
        var local=localDataDirectory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RaahatVPN");
        DataDirectory=IsPortable?Path.Combine(ApplicationDirectory,"data"):Path.GetFullPath(local);
        Directory.CreateDirectory(DataDirectory);
        foreach(var name in Allowed)Directory.CreateDirectory(GetSafePath(name));
    }
    public bool IsPortable{get;}
    public string ApplicationDirectory{get;}
    public string DataDirectory{get;}
    public string SettingsFilePath=>GetSafePath("settings.json");
    public string LogsDirectory=>GetDirectory("Logs");
    public string RuntimeDirectory=>GetDirectory("Runtime");
    public string CacheDirectory=>GetDirectory("Cache");
    public string UpdatesDirectory=>GetDirectory("Updates");
    public string DiagnosticsDirectory=>GetDirectory("Diagnostics");
    public string GetDirectory(string directoryName)
    {
        if(!Allowed.Contains(directoryName))throw new ArgumentOutOfRangeException(nameof(directoryName));
        var path=GetSafePath(directoryName);Directory.CreateDirectory(path);return path;
    }
    public string GetSafePath(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        if(Path.IsPathRooted(relativePath))throw new InvalidDataException("Absolute paths are not permitted.");
        var root=Path.GetFullPath(DataDirectory);
        var full=Path.GetFullPath(Path.Combine(root,relativePath));
        var prefix=root.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
        if(!full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&!string.Equals(full,root,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Path escapes application data directory.");
        return full;
    }
}