using System.Windows;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using System.Windows.Threading;

namespace RaahatVPN;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        StartupLog.Write("App.OnStartup entered.");
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            StartupLog.Write("AppDomain unhandled exception", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            StartupLog.Write("Unobserved task exception", args.Exception);
            args.SetObserved();
        };

        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        StartupLog.Write($"Application startup. OS={Environment.OSVersion}; 64BitOS={Environment.Is64BitOperatingSystem}; 64BitProcess={Environment.Is64BitProcess}; Version={typeof(App).Assembly.GetName().Version}");

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            StartupLog.Write("MainWindow constructed and Show() completed.");
        }
        catch (Exception ex)
        {
            StartupLog.Write("Fatal error while creating the main window", ex);
            MessageBox.Show(
                $"راحت VPN نتوانست پنجرهٔ اصلی را باز کند. گزارش خطا در مسیر زیر ذخیره شد:\n\n{StartupLog.LogPath}\n\n{ex.Message}",
                "خطا در شروع راحت VPN",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        StartupLog.Write("Unhandled WPF dispatcher exception", e.Exception);
        MessageBox.Show(
            $"یک خطا در برنامه رخ داد. جزئیات در فایل گزارش ذخیره شد:\n\n{StartupLog.LogPath}\n\n{e.Exception.Message}",
            "خطای راحت VPN",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
