namespace RaahatVPN.Services;

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 2;
    public string GitHubRepository { get; set; } = "idan8005/RaahatVPN";
    public string Language { get; set; } = "fa";
    public string Theme { get; set; } = "system";
    public bool EcoMode { get; set; }
    public bool AutoRefreshOnStart { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
}