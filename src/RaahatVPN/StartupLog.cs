namespace RaahatVPN;

internal static class StartupLog
{
    public static string LogPath
    {
        get
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RaahatVPN", "Logs");
            return Path.Combine(folder, "startup.log");
        }
    }

    public static void Write(string message, Exception? exception = null)
    {
        try
        {
            var path = LogPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var text = $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}";
            if (exception is not null)
                text += exception + Environment.NewLine;
            File.AppendAllText(path, text + Environment.NewLine);
        }
        catch
        {
            // Diagnostics must never prevent the application from starting.
        }
    }
}
