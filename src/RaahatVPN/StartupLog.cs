namespace RaahatVPN;

internal static class StartupLog
{
    private static readonly object Sync = new();
    private const long MaximumLogBytes = 2 * 1024 * 1024;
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
            lock (Sync)
            {
                var path = LogPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var previousPath = Path.ChangeExtension(path, ".previous.log");
                if (File.Exists(path) && new FileInfo(path).Length >= MaximumLogBytes)
                {
                    try
                    {
                        if (File.Exists(previousPath)) File.Delete(previousPath);
                        File.Move(path, previousPath);
                    }
                    catch
                    {
                        // Continue appending if rotation is temporarily blocked.
                    }
                }

                var text = $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}";
                if (exception is not null)
                    text += exception + Environment.NewLine;
                File.AppendAllText(path, text + Environment.NewLine);
            }
        }
        catch
        {
            // Diagnostics must never prevent the application from starting.
        }
    }
}
