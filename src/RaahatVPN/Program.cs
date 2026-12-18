using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace RaahatVPN;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        StartupLog.Write($"Native entry point reached. OS={Environment.OSVersion}; 64BitOS={Environment.Is64BitOperatingSystem}; 64BitProcess={Environment.Is64BitProcess}");

        try
        {
            var app = new App();
            StartupLog.Write("App object created.");
            app.InitializeComponent();
            StartupLog.Write("App XAML initialized.");
            return app.Run();
        }
        catch (Exception ex)
        {
            StartupLog.Write("Fatal exception before or during WPF startup", ex);
            try
            {
                MessageBox.Show(
                    $"راحت VPN هنگام شروع با خطا روبه‌رو شد. گزارش کامل در این مسیر ذخیره شده است:\n\n{StartupLog.LogPath}\n\n{ex}",
                    "خطای شروع راحت VPN",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch
            {
                // Preserve the diagnostic log even if the Windows message box cannot be displayed.
            }
            return 1;
        }
    }
}
