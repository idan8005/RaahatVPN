using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using RaahatVPN.Models;
using RaahatVPN.Services;

namespace RaahatVPN;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<VpnServer> _servers = new();
    private readonly VpnGateService _vpnGate = new();
    private readonly ProbeService _probe = new();
    private readonly OpenVpnService _openVpn = new();
    private readonly UpdateService _updates = new();
    private AppSettings _settings = new();
    private ICollectionView? _serverView;
    private bool _isConnected;
    private bool _allowClose;
    private bool _busy;
    private bool _isEnglish;

    public MainWindow()
    {
        InitializeComponent();
        ServerGrid.ItemsSource = _servers;
        _serverView = CollectionViewSource.GetDefaultView(_servers);
        _serverView.Filter = FilterServer;
        var appVersion = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.0.6";
        HeaderVersionText.Text = appVersion;
        FooterVersionText.Text = $"راحت VPN {appVersion}";
        _openVpn.LogReceived += OnVpnLog;
        _openVpn.ConnectionStateChanged += connected =>
        {
            if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
                Dispatcher.BeginInvoke(new Action(() => SetConnectionState(connected)));
        };
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _settings = await AppSettings.LoadAsync();
        RepositoryTextBox.Text = _settings.GitHubRepository;
        AutoRefreshCheckBox.IsChecked = _settings.AutoRefreshOnStart;
        _isEnglish = _settings.Language.Equals("en", StringComparison.OrdinalIgnoreCase);
        ApplyLanguage();
        if (_settings.AutoRefreshOnStart) await RefreshServersAsync();
    }

    private async Task RefreshServersAsync()
    {
        if (_busy) return;
        SetBusy(true, "در حال دریافت فهرست از VPN Gate و مسیرهای آینه‌ای…");
        try
        {
            var directory = await _vpnGate.GetServersAsync();
            var servers = directory.Servers;
            _servers.Clear();
            foreach (var server in servers) _servers.Add(server);
            _serverView?.Refresh();
            ListStatusText.Text = $"{servers.Count:N0} نقطهٔ اتصال یکتا از {directory.SuccessfulSources.Count} مسیر دریافت شد؛ در حال بررسی سرورها…";
            FooterStatusText.Text = "در حال بررسی دسترسی مسیرهای سرور";

            // Probe a practical shortlist; all discovered relays remain visible in the table.
            var candidates = servers
                .OrderBy(s => s.RestrictedNetworkPriority)
                .ThenByDescending(s => s.Score)
                .ThenByDescending(s => s.SpeedBitsPerSecond)
                .Take(160)
                .ToArray();
            await _probe.ProbeManyAsync(candidates, maxConcurrency: 24);
            ServerGrid.Items.Refresh();
            var mirrorWarning = directory.FailedSources.Count == 0 ? "" : $"؛ {directory.FailedSources.Count} مسیر دریافت ناموفق بود";
            ListStatusText.Text = $"{servers.Count:N0} نقطهٔ اتصال یکتا از {directory.SuccessfulSources.Count} مسیر دریافت شد؛ {candidates.Count(s => s.IsReachable):N0} مورد به بررسی اولیه پاسخ دادند{mirrorWarning}.";
            FooterStatusText.Text = "فهرست ادغام و سرورهای تکراری حذف شدند";
        }
        catch (Exception ex)
        {
            ListStatusText.Text = "دریافت فهرست ناموفق بود.";
            FooterStatusText.Text = "خطا در دریافت سرورها";
            MessageBox.Show(this, ex.Message, "خطا در دریافت سرورها", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private bool FilterServer(object item)
    {
        if (item is not VpnServer server) return false;
        var query = SearchBox?.Text?.Trim();
        if (string.IsNullOrWhiteSpace(query)) return true;
        return server.Country.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
               server.IpAddress.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               server.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
               server.CountryCode.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => _serverView?.Refresh();

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshServersAsync();

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (ServerGrid.SelectedItem is not VpnServer server)
        {
            MessageBox.Show(this, "ابتدا یک سرور را از فهرست انتخاب کنید.", "انتخاب سرور", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await ConnectOneAsync(server);
    }

    private async void AutoConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isConnected || _busy) return;
        if (_servers.Count == 0)
        {
            await RefreshServersAsync();
            if (_servers.Count == 0) return;
        }
        var best = _servers
            .OrderBy(s => s.RestrictedNetworkPriority)
            .ThenByDescending(s => s.IsReachable)
            .ThenBy(s => s.MeasuredLatencyMs ?? (int)Math.Clamp(s.SourcePingMs ?? int.MaxValue, 0, int.MaxValue))
            .ThenByDescending(s => s.SpeedBitsPerSecond)
            .ThenByDescending(s => s.Score)
            .Take(8)
            .ToArray();

        SetBusy(true, "اتصال خودکار: ابتدا مسیرهای سازگارتر با شبکه‌های محدود و سپس گزینه‌های جایگزین آزمایش می‌شوند…");
        try
        {
            Exception? lastError = null;
            foreach (var server in best)
            {
                ListStatusText.Text = $"تلاش برای اتصال به {server.Country} — {server.IpAddress}:{server.Port} ({server.Protocol})";
                try
                {
                    await _openVpn.ConnectAsync(server);
                    ServerGrid.SelectedItem = server;
                    ListStatusText.Text = $"به {server.Country} متصل شدید.";
                    return;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    AppendLog($"تلاش ناموفق {server.IpAddress}: {ex.Message}");
                }
            }
            MessageBox.Show(this, $"اتصال به سرورهای آزمایش‌شده ناموفق بود.\n{lastError?.Message}", "اتصال خودکار ناموفق", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private async Task ConnectOneAsync(VpnServer server)
    {
        if (_busy || _isConnected) return;
        SetBusy(true, "در حال برقراری تونل OpenVPN…");
        try
        {
            await _openVpn.ConnectAsync(server);
            ListStatusText.Text = $"اتصال به {server.Country} برقرار شد.";
            AppendLog("اتصال با موفقیت کامل شد.");
        }
        catch (Exception ex)
        {
            SetConnectionState(false);
            ListStatusText.Text = "اتصال برقرار نشد.";
            AppendLog("خطای اتصال: " + ex.Message);
            MessageBox.Show(this, ex.Message, "اتصال ناموفق", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private async void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true, "در حال قطع اتصال…");
        try
        {
            await _openVpn.DisconnectAsync();
            ListStatusText.Text = "VPN قطع شد.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "خطا", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { SetBusy(false); SetConnectionState(false); }
    }

    private async void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        try { _settings.GitHubRepository = UpdateService.NormalizeRepository(RepositoryTextBox.Text); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "نام مخزن نامعتبر است", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        _settings.AutoRefreshOnStart = AutoRefreshCheckBox.IsChecked == true;
        _settings.Language = _isEnglish ? "en" : "fa";
        try
        {
            // Validation is shared with the updater to reject malformed owner/repository values.
            await _settings.SaveAsync();
            FooterStatusText.Text = "تنظیمات ذخیره شد";
            MessageBox.Show(this, "تنظیمات ذخیره شد.", "راحت VPN", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "ذخیره تنظیمات ناموفق", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true, "در حال بررسی نسخهٔ جدید در GitHub…");
        try
        {
            var repository = RepositoryTextBox.Text.Trim();
            var update = await _updates.CheckAsync(repository);
            if (update is null)
            {
                MessageBox.Show(this, "این نسخه جدیدترین نسخهٔ منتشرشده است.", "به‌روزرسانی", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var answer = MessageBox.Show(this, $"نسخهٔ {update.Version} منتشر شده است.\nنصب‌کننده از GitHub دریافت و با SHA-256 بررسی می‌شود. ادامه می‌دهید؟", "نسخهٔ جدید", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            var progress = new Progress<int>(p => FooterStatusText.Text = $"دانلود به‌روزرسانی: {p}%");
            var installer = await _updates.DownloadAndVerifyAsync(update, progress);
            await _openVpn.DisconnectAsync();
            MessageBox.Show(this, "فایل دانلود شد و SHA-256 آن تأیید شد. نصب‌کننده باز می‌شود؛ برنامه بسته خواهد شد.", "آمادهٔ نصب", MessageBoxButton.OK, MessageBoxImage.Information);
            UpdateService.LaunchInstallerAndExit(installer);
            _allowClose = true;
            Close();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "بررسی به‌روزرسانی ناموفق", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { SetBusy(false); }
    }

    private async void InstallOpenVpnButton_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Windows Package Manager تلاش می‌کند نسخهٔ OpenVPN موجود در مخزن بسته‌های ویندوز را نصب کند. برای نصب ممکن است تأیید مدیر سیستم لازم باشد. ادامه می‌دهید؟",
            "نصب OpenVPN", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            SetBusy(true, "در حال اجرای نصب OpenVPN با winget…");
            var exitCode = await OpenVpnService.InstallWithWingetAsync();
            if (exitCode == 0)
                MessageBox.Show(this, "فرمان نصب پایان یافت. برنامه را دوباره باز کنید تا وجود openvpn.exe بررسی شود.", "نصب OpenVPN", MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show(this, $"winget با کد {exitCode} پایان یافت. از صفحهٔ رسمی OpenVPN کمک بگیرید.", "نصب OpenVPN", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "نصب ناموفق", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { SetBusy(false); }
    }

    private void OpenVpnSiteButton_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo("https://community.openvpn.net/Downloads") { UseShellExecute = true });


    private void LanguageButton_Click(object sender, RoutedEventArgs e)
    {
        _isEnglish = !_isEnglish;
        ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        if (_isEnglish)
        {
            FlowDirection = FlowDirection.LeftToRight;
            Title = "Raahat VPN";
            AppTitleText.Text = "Raahat VPN";
            AppSubtitleText.Text = "Find and connect to free public VPN relays";
            LanguageButton.Content = "فارسی";
            ServersTab.Header = "Servers";
            SettingsTab.Header = "Settings";
            SearchBox.ToolTip = "Search by country or IP";
            RefreshButton.Content = "Refresh servers";
            AutoConnectButton.Content = "Auto-connect best";
            ConnectButton.Content = "Connect selected";
            DisconnectButton.Content = "Disconnect";
            SettingsTitleText.Text = "Application settings";
            GitHubLabelText.Text = "GitHub repository for updates";
            AutoRefreshCheckBox.Content = "Refresh server list when the app starts";
            SaveSettingsButton.Content = "Save settings";
            CheckUpdateButton.Content = "Check for updates";
            OpenVpnTitleText.Text = "OpenVPN engine";
            OpenVpnDescText.Text = "OpenVPN Community must be installed on Windows. This application does not use WireGuard.";
            InstallOpenVpnButton.Content = "Install OpenVPN with winget";
            OpenVpnSiteButton.Content = "Official download page";
            ServerGrid.Columns[0].Header = "Country";
            ServerGrid.Columns[1].Header = "Name / Host";
            ServerGrid.Columns[2].Header = "IP";
            ServerGrid.Columns[3].Header = "Protocol";
            ServerGrid.Columns[4].Header = "Port";
            ServerGrid.Columns[5].Header = "Measured ping";
            ServerGrid.Columns[6].Header = "Source ping";
            ServerGrid.Columns[7].Header = "Advertised speed";
            ServerGrid.Columns[8].Header = "Users";
            ServerGrid.Columns[9].Header = "Uptime";
            ServerGrid.Columns[10].Header = "Source score";
            ServerGrid.Columns[11].Header = "Probe status";
            ServerGrid.Columns[12].Header = "Directory sources";
            ConnectionStatusText.Text = _isConnected ? "● Connected" : "● Disconnected";
            FooterInfoText.Text = "Server directory: VPN Gate + GitHub/CDN mirrors  |  Tunnel: OpenVPN Community";
            FooterVersionText.Text = $"Raahat VPN {HeaderVersionText.Text}";
        }
        else
        {
            FlowDirection = FlowDirection.RightToLeft;
            Title = "راحت VPN";
            AppTitleText.Text = "راحت VPN";
            AppSubtitleText.Text = "پیدا کردن و اتصال به سرورهای عمومی رایگان";
            LanguageButton.Content = "English";
            ServersTab.Header = "سرورها";
            SettingsTab.Header = "تنظیمات";
            SearchBox.ToolTip = "جست‌وجوی کشور یا IP";
            RefreshButton.Content = "به‌روزرسانی فهرست";
            AutoConnectButton.Content = "اتصال خودکار به بهترین";
            ConnectButton.Content = "اتصال به سرور انتخابی";
            DisconnectButton.Content = "قطع اتصال";
            SettingsTitleText.Text = "تنظیمات برنامه";
            GitHubLabelText.Text = "مخزن GitHub برای دریافت به‌روزرسانی";
            AutoRefreshCheckBox.Content = "هنگام اجرای برنامه، فهرست سرورها به‌روزرسانی شود";
            SaveSettingsButton.Content = "ذخیره تنظیمات";
            CheckUpdateButton.Content = "بررسی به‌روزرسانی برنامه";
            OpenVpnTitleText.Text = "موتور اتصال OpenVPN";
            OpenVpnDescText.Text = "برای ایجاد تونل VPN باید OpenVPN Community روی ویندوز نصب باشد. برنامه از WireGuard استفاده نمی‌کند.";
            InstallOpenVpnButton.Content = "نصب OpenVPN با winget";
            OpenVpnSiteButton.Content = "صفحهٔ رسمی دانلود";
            ServerGrid.Columns[0].Header = "کشور";
            ServerGrid.Columns[1].Header = "نام / میزبان";
            ServerGrid.Columns[2].Header = "IP";
            ServerGrid.Columns[3].Header = "پروتکل";
            ServerGrid.Columns[4].Header = "پورت";
            ServerGrid.Columns[5].Header = "پینگ واقعی";
            ServerGrid.Columns[6].Header = "پینگ منبع";
            ServerGrid.Columns[7].Header = "سرعت اعلامی";
            ServerGrid.Columns[8].Header = "کاربران";
            ServerGrid.Columns[9].Header = "مدت فعالیت";
            ServerGrid.Columns[10].Header = "امتیاز منبع";
            ServerGrid.Columns[11].Header = "وضعیت بررسی";
            ServerGrid.Columns[12].Header = "مسیرهای فهرست";
            ConnectionStatusText.Text = _isConnected ? "● متصل" : "● قطع";
            FooterInfoText.Text = "فهرست: VPN Gate + آینه‌های GitHub/CDN  |  تونل: OpenVPN Community";
            FooterVersionText.Text = $"راحت VPN {HeaderVersionText.Text}";
        }
    }

    private void OnVpnLog(string line) => Dispatcher.BeginInvoke(new Action(() => AppendLog(line)));

    private void AppendLog(string line)
    {
        FooterStatusText.Text = line.Length > 80 ? line[..80] + "…" : line;
    }

    private void SetConnectionState(bool connected)
    {
        _isConnected = connected;
        ConnectionStatusText.Text = connected ? "● متصل" : "● قطع";
        ConnectionStatusText.Foreground = connected ? new SolidColorBrush(Color.FromRgb(14, 159, 110)) : new SolidColorBrush(Color.FromRgb(180, 35, 24));
        DisconnectButton.IsEnabled = connected;
        ConnectButton.IsEnabled = !connected && !_busy;
        AutoConnectButton.IsEnabled = !connected && !_busy;
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        if (!string.IsNullOrWhiteSpace(message)) FooterStatusText.Text = message;
        RefreshButton.IsEnabled = !busy && !_isConnected;
        ConnectButton.IsEnabled = !busy && !_isConnected;
        AutoConnectButton.IsEnabled = !busy && !_isConnected;
        DisconnectButton.IsEnabled = !busy && _isConnected;
        SaveSettingsButton.IsEnabled = !busy;
        CheckUpdateButton.IsEnabled = !busy;
        InstallOpenVpnButton.IsEnabled = !busy;
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        if (_openVpn.IsRunning)
        {
            e.Cancel = true;
            _allowClose = true;
            try { await _openVpn.DisconnectAsync(); }
            finally { await _openVpn.DisposeAsync(); Close(); }
        }
        else
        {
            _allowClose = true;
            await _openVpn.DisposeAsync();
        }
    }
}
