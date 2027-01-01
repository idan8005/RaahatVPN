using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using Color = System.Windows.Media.Color;
using RaahatVPN.Models;
using RaahatVPN.Services;

namespace RaahatVPN;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<VpnServer> _servers = new();
    private readonly SubscriptionService _subscriptions = new();
    private readonly SingBoxService _singBox = new();
    
    private readonly UpdateService _updates = new();
    private AppSettings _settings = new();
    private ICollectionView? _serverView;
    private bool _isConnected;
    private bool _isConnecting;
    private bool _isDisconnecting;
    private bool _shutdownInProgress;
    private bool _allowClose;
    private bool _exitRequested;
    private bool _busy;
    private bool _isEnglish;
    private Forms.NotifyIcon? _trayIcon;
    private Drawing.Icon? _trayIconImage;
    private Forms.ContextMenuStrip? _trayMenu;
    private Forms.ToolStripMenuItem? _trayShowItem;
    private Forms.ToolStripMenuItem? _trayConnectItem;
    private Forms.ToolStripMenuItem? _trayDisconnectItem;
    private Forms.ToolStripMenuItem? _trayExitItem;

    public MainWindow()
    {
        InitializeComponent();
        InitializeTrayIcon();
        ServerGrid.ItemsSource = _servers;
        ServerGrid.SelectionChanged += (_, _) => UpdateActionButtons();
        _serverView = CollectionViewSource.GetDefaultView(_servers);
        _serverView.Filter = FilterServer;
        var appVersion = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.2.0";
        HeaderVersionText.Text = appVersion;
        FooterVersionText.Text = $"راحت VPN {appVersion}";
        Title = $"راحت VPN {appVersion}";
        _singBox.LogReceived += OnVpnLog;
        _singBox.ConnectionStateChanged += connected =>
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
        CloseToTrayCheckBox.IsChecked = _settings.CloseToTray;
        _isEnglish = _settings.Language.Equals("en", StringComparison.OrdinalIgnoreCase);
        ApplyLanguage();
        if (_settings.AutoRefreshOnStart) await RefreshServersAsync();
    }

    private async Task RefreshServersAsync()
    {
        if (_busy || _isConnected || _isConnecting || _isDisconnecting || _shutdownInProgress)
            return;

        SetBusy(true, "در حال دریافت تازه‌ترین فهرست سرورها از منابع آنلاین…");
        var previousProfiles = _servers.ToArray();
        var receivedNewDirectory = false;
        if (previousProfiles.Length > 0)
            ListStatusText.Text = _isEnglish
                ? $"Refreshing sources; keeping {previousProfiles.Length:N0} previous profiles visible until new results arrive…"
                : $"در حال تازه‌سازی منابع؛ {previousProfiles.Length:N0} پروفایل قبلی تا دریافت نتیجه جدید حفظ می‌شوند…";

        try
        {
            var directory = await _subscriptions.GetServersAsync();
            // Replace the previous snapshot only after a complete directory response.
            // Keep every deduplicated profile from every feed in this one table.
            // Only the first 48 are tested automatically to keep refresh responsive.
            var allProfiles = directory.Servers.ToArray();
            _servers.Clear();
            receivedNewDirectory = true;
            foreach (var profile in allProfiles)
            {
                profile.IsReachable = false;
                profile.MeasuredLatencyMs = null;
                profile.ProbeStatus = ServerListFilter.PendingStatusText;
                _servers.Add(profile);
            }

            var candidates = allProfiles.Take(48).ToArray();
            _serverView?.Refresh();
            ServerGrid.Items.Refresh();

            ListStatusText.Text =
                $"{allProfiles.Length:N0} پروفایل یکتا از {directory.SuccessfulSources.Count:N0} منبع در یک جدول قرار گرفت؛ در حال آزمایش ۴۸ گزینهٔ نخست…";
            FooterStatusText.Text = "تمام پروفایل‌ها در همین جدول دیده می‌شوند؛ موارد «در انتظار آزمون» هنوز تأیید نشده‌اند.";

            var verified = await _singBox.ValidateManyAsync(
                candidates,
                maxConcurrency: 12,
                perServerTimeout: TimeSpan.FromSeconds(6),
                progress: (done, total, server) =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_shutdownInProgress) return;
                        ListStatusText.Text = $"آزمایش سرورها: {done:N0} از {total:N0} — {server.IpAddress}";
                    }));
                });

            // Keep all discovered rows together: verified first, failed next, and
            // untested profiles last. The auto-connect action uses verified rows only.
            var orderedProfiles = _servers
                .OrderBy(profile => profile.IsReachable ? 0 :
                    profile.ProbeStatus == ServerListFilter.PendingStatusText ? 1 : 2)
                .ThenBy(profile => profile.MeasuredLatencyMs ?? int.MaxValue)
                .ThenBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            _servers.Clear();
            foreach (var profile in orderedProfiles)
                _servers.Add(profile);

            _serverView?.Refresh();
            ServerGrid.Items.Refresh();

            var failedSources = directory.FailedSources.Count == 0
                ? ""
                : $"؛ {directory.FailedSources.Count} منبع دریافت ناموفق بود";
            ListStatusText.Text =
                $"{allProfiles.Length:N0} پروفایل یکتا در یک جدول؛ {candidates.Length:N0} آزمایش شد و {verified.Count:N0} اتصال HTTPS موفق داشت{failedSources}.";
            FooterStatusText.Text = "همه پروفایل‌ها یکجا نمایش داده می‌شوند؛ اتصال خودکار فقط از گزینه‌های آزمایش‌شده و موفق استفاده می‌کند.";
        }
        catch (Exception ex)
        {
            // Do not discard the last good snapshot when a later subscription fetch fails.
            // If a new directory was received, keep its rows visible with an explicit status.
            if (receivedNewDirectory)
            {
                foreach (var profile in _servers.Where(profile => !profile.IsReachable &&
                             profile.ProbeStatus == ServerListFilter.PendingStatusText))
                    profile.ProbeStatus = "آزمون انجام نشد؛ موتور یا اتصال را بررسی کنید";
            }
            _serverView?.Refresh();
            ServerGrid.Items.Refresh();
            ListStatusText.Text = receivedNewDirectory
                ? (_servers.Count > 0
                    ? $"{_servers.Count:N0} پروفایل دریافت شد؛ آزمایش خودکار تکمیل نشد."
                    : "دریافت پروفایل جدید خالی بود؛ فهرست تازه‌سازی شد.")
                : (previousProfiles.Length > 0
                    ? (_isEnglish
                        ? $"Refresh failed; the previous {previousProfiles.Length:N0} profiles were kept."
                        : $"تازه‌سازی ناموفق بود؛ {previousProfiles.Length:N0} پروفایل قبلی حفظ شد.")
                    : (_isEnglish ? "Could not retrieve subscriptions." : "دریافت سابسکریپشن‌ها ناموفق بود."));
            FooterStatusText.Text = receivedNewDirectory
                ? "پروفایل‌های دریافت‌شده در جدول باقی مانده‌اند؛ تا تأیید آزمون، اتصال خودکار از آن‌ها استفاده نمی‌کند."
                : (_isEnglish ? "The last available server list is still shown." : "فهرست قبلی سرورها همچنان نمایش داده می‌شود.");
            MessageBox.Show(this, ex.Message, "خطا در دریافت یا آزمایش سرورها",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private bool FilterServer(object item)
    {
        if (item is not VpnServer server) return false;

        var protocol = (ProtocolFilterComboBox?.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString();
        var validation = (ValidationFilterComboBox?.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString();
        return ServerListFilter.Matches(server, SearchBox?.Text, protocol, validation);
    }

    private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        => _serverView?.Refresh();

    private void ServerFilter_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        => _serverView?.Refresh();

    private async void ServerGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ServerGrid.SelectedItem is VpnServer server)
            await ConnectOneAsync(server);
    }

    private void ServerGrid_PreviewMouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var current = e.OriginalSource as DependencyObject;
        while (current is not null && current is not System.Windows.Controls.DataGridRow)
            current = VisualTreeHelper.GetParent(current);

        if (current is System.Windows.Controls.DataGridRow row)
            ServerGrid.SelectedItem = row.Item;
    }

    private async Task ConnectSelectedServerAsync()
    {
        if (ServerGrid.SelectedItem is not VpnServer server)
        {
            MessageBox.Show(this,
                _isEnglish ? "Select a server from the list first." : "ابتدا یک سرور را از فهرست انتخاب کنید.",
                _isEnglish ? "Select a server" : "انتخاب سرور",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await ConnectOneAsync(server);
    }

    private async void ServerContextConnect_Click(object sender, RoutedEventArgs e)
        => await ConnectSelectedServerAsync();

    private void ServerContextCopyHost_Click(object sender, RoutedEventArgs e)
    {
        if (ServerGrid.SelectedItem is not VpnServer server) return;
        try
        {
            System.Windows.Clipboard.SetText($"{server.IpAddress}:{server.Port}");
            FooterStatusText.Text = _isEnglish ? "Server address copied." : "نشانی سرور کپی شد.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message,
                _isEnglish ? "Clipboard error" : "خطا در کپی‌کردن",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void MenuConnect_Click(object sender, RoutedEventArgs e)
        => await ConnectSelectedServerAsync();

    private async void MenuAutoConnect_Click(object sender, RoutedEventArgs e)
        => await AutoConnectToBestServerAsync();

    private async void MenuDisconnect_Click(object sender, RoutedEventArgs e)
        => await DisconnectVpnAsync();

    private async void MenuRefresh_Click(object sender, RoutedEventArgs e)
        => await RefreshServersAsync();

    private void MenuServers_Click(object sender, RoutedEventArgs e)
        => MainTabs.SelectedItem = ServersTab;

    private void MenuSettings_Click(object sender, RoutedEventArgs e)
        => MainTabs.SelectedItem = SettingsTab;

    private void MenuLanguage_Click(object sender, RoutedEventArgs e)
        => LanguageButton_Click(sender, e);

    private void MenuExit_Click(object sender, RoutedEventArgs e)
    {
        _exitRequested = true;
        Close();
    }

    private void MenuAbout_Click(object sender, RoutedEventArgs e)
    {
        var version = HeaderVersionText.Text;
        var message = _isEnglish
            ? $"Raahat VPN {version}\nA Windows client for public V2Ray-compatible profiles."
            : $"راحت VPN نسخه {version}\nبرنامه ویندوز برای پروفایل‌های عمومی سازگار با V2Ray.";
        MessageBox.Show(this, message, _isEnglish ? "About Raahat VPN" : "درباره راحت VPN",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void MenuGitHub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/idan8005/RaahatVPN") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, _isEnglish ? "Could not open GitHub" : "بازکردن GitHub ناموفق بود",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        var modifiers = System.Windows.Input.Keyboard.Modifiers;

        if (modifiers == System.Windows.Input.ModifierKeys.Control && key is System.Windows.Input.Key.D1 or System.Windows.Input.Key.NumPad1)
        {
            MainTabs.SelectedItem = ServersTab;
            e.Handled = true;
            return;
        }

        if (modifiers == System.Windows.Input.ModifierKeys.Control && key is System.Windows.Input.Key.D2 or System.Windows.Input.Key.NumPad2)
        {
            MainTabs.SelectedItem = SettingsTab;
            e.Handled = true;
            return;
        }

        if (modifiers == System.Windows.Input.ModifierKeys.Control && key == System.Windows.Input.Key.Enter)
        {
            e.Handled = true;
            await AutoConnectToBestServerAsync();
            return;
        }

        if (key == System.Windows.Input.Key.F5)
        {
            e.Handled = true;
            await RefreshServersAsync();
            return;
        }

        if (key == System.Windows.Input.Key.Enter && ServerGrid.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            await ConnectSelectedServerAsync();
            return;
        }

        if (key == System.Windows.Input.Key.Escape && (_isConnecting || _isConnected))
        {
            e.Handled = true;
            await DisconnectVpnAsync();
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshServersAsync();

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
        => await ConnectSelectedServerAsync();

    private async void AutoConnectButton_Click(object sender, RoutedEventArgs e)
        => await AutoConnectToBestServerAsync();

    private async Task AutoConnectToBestServerAsync()
    {
        if (_isConnected || _isConnecting || _isDisconnecting || _busy || _shutdownInProgress)
            return;

        // Always retrieve and retest the current directory for every Auto Connect request.
        await RefreshServersAsync();
        if (_shutdownInProgress) return;

        var candidates = AutoConnectPolicy.SelectCandidates(_servers);

        if (candidates.Length == 0)
        {
            if (!_shutdownInProgress)
                MessageBox.Show(this,
                    "هنوز هیچ پروفایل آزمایش‌شده‌ای دسترسی HTTPS موفق نداشته است. می‌توانید یک ردیف در انتظار آزمون را دستی انتخاب کنید یا فهرست را تازه‌سازی کنید.",
                    "سرور تأییدشده‌ای پیدا نشد", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _isConnecting = true;
        SetBusy(true,
            $"اتصال خودکار: حداکثر {candidates.Length:N0} گزینهٔ تأییدشده بررسی می‌شود؛ برای لغو «قطع اتصال» را بزنید.");
        var attempted = 0;
        Exception? lastError = null;
        try
        {
            foreach (var server in candidates)
            {
                if (_shutdownInProgress) break;
                attempted++;
                ListStatusText.Text =
                    $"تلاش {attempted:N0} از {candidates.Length:N0}: {server.Country} — {server.IpAddress}:{server.Port} ({server.Protocol})";
                FooterStatusText.Text = "در حال اتصال و بررسی اینترنت واقعی داخل تونل…";
                try
                {
                    await _singBox.ConnectAsync(
                        server, connectionTimeout: TimeSpan.FromSeconds(18));
                    server.IsReachable = true;
                    server.ProbeStatus = "اتصال کامل و اینترنت تأیید شد";
                    ServerGrid.SelectedItem = server;
                    ListStatusText.Text = $"اتصال اینترنت تأیید شد؛ متصل به {server.Country} — {server.IpAddress}.";
                    FooterStatusText.Text = "VPN متصل است.";
                    return;
                }
                catch (OperationCanceledException ex)
                {
                    lastError = ex;
                    break;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    server.IsReachable = false;
                    server.ProbeStatus = "آزمون تونل کامل ناموفق؛ برای تلاش بعدی نگه داشته شد";
                    _serverView?.Refresh();
                    AppendLog($"سرور {server.IpAddress} اتصال کامل نداشت: {ex.Message}");
                }
            }

            if (!_shutdownInProgress && lastError is OperationCanceledException)
            {
                ListStatusText.Text = "جست‌وجوی اتصال لغو شد و تونل قبلی پاک‌سازی شد.";
            }
            else if (!_shutdownInProgress)
            {
                MessageBox.Show(this,
                    $"از {attempted:N0} گزینهٔ سریع امتحان‌شده، هیچ‌کدام اینترنت داخل تونل ندادند.\n" +
                    $"{lastError?.Message ?? "سرور دیگری در فهرست باقی نمانده است."}",
                    "اتصال خودکار ناموفق", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            _isConnecting = false;
            SetBusy(false);
        }
    }

    private async Task ConnectOneAsync(VpnServer server)
    {
        if (_busy || _isConnected || _isConnecting || _isDisconnecting || _shutdownInProgress) return;
        _isConnecting = true;
        SetBusy(true, "در حال اتصال sing-box؛ حداکثر ۲۵ ثانیه… برای لغو «قطع اتصال» را بزنید.");
        try
        {
            server.ProbeStatus = "در حال آزمایش اتصال کامل…";
            await _singBox.ConnectAsync(server);
            server.IsReachable = true;
            server.ProbeStatus = "اتصال کامل و اینترنت تأیید شد";
            ListStatusText.Text = $"اتصال به {server.Country} برقرار شد.";
            AppendLog("اتصال با موفقیت کامل شد.");
        }
        catch (OperationCanceledException)
        {
            SetConnectionState(false);
            server.IsReachable = false;
            server.ProbeStatus = _isEnglish
                ? "Connection attempt cancelled"
                : "تلاش اتصال لغو شد";
            _serverView?.Refresh();
            if (!_shutdownInProgress)
                ListStatusText.Text = _isEnglish
                    ? "Connection cancelled; network resources are being restored."
                    : "اتصال لغو شد؛ منابع شبکه در حال بازیابی هستند.";
        }
        catch (Exception ex)
        {
            SetConnectionState(false);
            ListStatusText.Text = "اتصال برقرار نشد.";
            server.IsReachable = false;
            server.ProbeStatus = "آزمون تونل کامل ناموفق؛ برای تلاش بعدی نگه داشته شد";
            _serverView?.Refresh();
            AppendLog("خطای اتصال: " + ex.Message);
            if (!_shutdownInProgress)
                MessageBox.Show(this, ex.Message, "اتصال ناموفق", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _isConnecting = false;
            SetBusy(false);
        }
    }

    private async void DisconnectButton_Click(object sender, RoutedEventArgs e)
        => await DisconnectVpnAsync();

    private async Task DisconnectVpnAsync()
    {
        if (_isDisconnecting || _shutdownInProgress) return;
        if (!_isConnecting && !_isConnected && !_singBox.IsRunning) return;

        _isDisconnecting = true;
        SetBusy(true, _isConnecting
            ? "در حال لغو اتصال و پاک‌سازی تونل…"
            : "در حال قطع کنترل‌شده VPN و بازیابی شبکه…");
        try
        {
            await _singBox.DisconnectAsync();
            ListStatusText.Text = "VPN قطع شد؛ فرایند sing-box متوقف و نشست پاک‌سازی شد.";
            FooterStatusText.Text = "اتصال قطع است و شبکه به حالت عادی برگشته است.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "خطا در قطع اتصال", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _isDisconnecting = false;
            SetConnectionState(false);
            SetBusy(false);
        }
    }

    private async void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        try { _settings.GitHubRepository = UpdateService.NormalizeRepository(RepositoryTextBox.Text); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "نام مخزن نامعتبر است", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        _settings.AutoRefreshOnStart = AutoRefreshCheckBox.IsChecked == true;
        _settings.CloseToTray = CloseToTrayCheckBox.IsChecked == true;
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
            await _singBox.DisconnectAsync();
            MessageBox.Show(this, "فایل نصب دریافت و سلامت آن تأیید شد. پس از خروج کامل برنامه، نصب‌کننده باز می‌شود و نسخه فعلی را به‌روزرسانی می‌کند.", "آمادهٔ نصب", MessageBoxButton.OK, MessageBoxImage.Information);
            UpdateService.ScheduleInstallerAfterExit(installer, Environment.ProcessId);
            _exitRequested = true;
            Close();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "بررسی به‌روزرسانی ناموفق", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { SetBusy(false); }
    }

    private async void InstallEngineButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            SetBusy(true, "در حال دریافت و بررسی موتور رسمی sing-box و درایور TUN…");
            var executable = await _singBox.EnsureRuntimeAsync();
            MessageBox.Show(this,
                "موتور sing-box و درایور رسمی Wintun با موفقیت دریافت و بررسی شدند. اکنون می‌توانید فهرست سرورها را تازه‌سازی کنید.",
                "آماده‌سازی موتور اتصال", MessageBoxButton.OK, MessageBoxImage.Information);
            FooterStatusText.Text = Path.GetFileName(executable) + " آماده است.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "آماده‌سازی موتور ناموفق", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private void EngineSiteButton_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo("https://github.com/SagerNet/sing-box/releases") { UseShellExecute = true });


    private async void LanguageButton_Click(object sender, RoutedEventArgs e)
    {
        _isEnglish = !_isEnglish;
        _settings.Language = _isEnglish ? "en" : "fa";
        ApplyLanguage();
        try
        {
            await _settings.SaveAsync();
        }
        catch (Exception ex)
        {
            AppendLog((_isEnglish ? "Could not save language preference: " : "ذخیره زبان ناموفق بود: ") + ex.Message);
        }
    }

    private void ApplyLanguage()
    {
        if (_isEnglish)
        {
            FlowDirection = System.Windows.FlowDirection.LeftToRight;
            Title = $"Raahat VPN {HeaderVersionText.Text}";
            AppTitleText.Text = "Raahat VPN";
            FileMenuItem.Header = "_File";
            ConnectionMenuItem.Header = "_Connection";
            ViewMenuItem.Header = "_View";
            HelpMenuItem.Header = "_Help";
            MenuExitItem.Header = "E_xit";
            MenuConnectItem.Header = "Connect selected";
            MenuAutoConnectItem.Header = "Connect automatically";
            MenuDisconnectItem.Header = "Disconnect";
            MenuRefreshItem.Header = "Refresh server list";
            MenuServersItem.Header = "Servers";
            MenuSettingsItem.Header = "Settings";
            MenuLanguageItem.Header = "Switch to Persian";
            MenuAboutItem.Header = "About Raahat VPN";
            MenuGitHubItem.Header = "Official GitHub repository";
            ProtocolAllItem.Content = "All protocols";
            ValidationAllItem.Content = "All servers";
            ValidationVerifiedItem.Content = "Verified";
            ValidationPendingItem.Content = "Waiting";
            ValidationFailedItem.Content = "Failed";
            GeneralSectionTitleText.Text = "General preferences";
            CloseToTrayCheckBox.Content = "Keep Raahat VPN running in the notification area when the window is closed";
            DiagnosticsDescriptionText.Text = "Create a support ZIP with app logs and system information. Server profiles and subscription links are excluded.";
            ExportDiagnosticsButton.Content = "Create diagnostic ZIP";
            if (ServerGrid.ContextMenu is System.Windows.Controls.ContextMenu englishContextMenu &&
                englishContextMenu.Items.Count >= 2)
            {
                ((System.Windows.Controls.MenuItem)englishContextMenu.Items[0]).Header = "Connect to this server";
                ((System.Windows.Controls.MenuItem)englishContextMenu.Items[1]).Header = "Copy host and port";
            }
            AppSubtitleText.Text = "Find and connect to public V2Ray profiles";
            LanguageButton.Content = "فارسی";
            ServersTab.Header = "Servers";
            SettingsTab.Header = "Settings";
            SearchBox.ToolTip = "Search by profile name or host";
            RefreshButton.Content = "Refresh servers";
            AutoConnectButton.Content = "Auto-connect best";
            ConnectButton.Content = "Connect selected";
            DisconnectButton.Content = "Disconnect";
            SettingsTitleText.Text = "Application settings";
            SettingsIntroText.Text = "Manage updates, connection engine and app preferences.";
            ConnectionLabelText.Text = "Connection status";
            ConnectionCaptionText.Text = _isConnected ? "Internet access through the VPN tunnel has been verified." : "The connection is confirmed only after an internet test through the tunnel.";
            QuickConnectTitleText.Text = "Smart connection";
            QuickConnectDescriptionText.Text = "The best available option is selected automatically.";
            UpdateSectionTitleText.Text = "Update center";
            UpdateDescriptionText.Text = "Downloads the latest official release, verifies the installer with SHA-256 and updates your existing installation.";
            SecurityTitleText.Text = "Security and limitations";
            SecurityDescriptionText.Text = "Public V2Ray profiles are operated by third parties. Their availability, speed and privacy are not guaranteed. All discovered profiles remain in the unified list with an explicit test status. Auto-connect uses only verified profiles, and manual connections undergo a full-tunnel test before success is reported. Do not use public profiles for banking or confidential data.";
            GitHubLabelText.Text = "GitHub repository for updates";
            AutoRefreshCheckBox.Content = "Refresh server list when the app starts";
            SaveSettingsButton.Content = "Save settings";
            CheckUpdateButton.Content = "Check for updates";
            EngineTitleText.Text = "sing-box tunnel engine";
            EngineDescText.Text = "The official sing-box core and signed Wintun tunnel driver are downloaded and SHA-256 verified automatically. VLESS, VMess, Trojan and Shadowsocks profiles are supported.";
            EngineFootnoteText.Text = "Each discovered profile remains visible with its test result; unverified profiles are not used for automatic connection.";
            ServerValidationHintText.Text = "All unique profiles share one table. Only verified profiles are used for auto-connect.";
            InstallEngineButton.Content = "Install / update sing-box engine";
            EngineSiteButton.Content = "Official sing-box releases";
            ServerGrid.Columns[0].Header = "Profile";
            ServerGrid.Columns[1].Header = "Host / IP";
            ServerGrid.Columns[2].Header = "Protocol";
            ServerGrid.Columns[3].Header = "Port";
            ServerGrid.Columns[4].Header = "Measured latency";
            ServerGrid.Columns[5].Header = "Subscription source";
            ServerGrid.Columns[6].Header = "Connectivity test";
            ConnectionStatusText.Text = _isConnected ? "● Connected" : "● Disconnected";
            FooterInfoText.Text = "Sources: public V2Ray subscriptions  |  Tunnel: sing-box / Wintun";
            ProtocolFilterComboBox.ToolTip = "Filter by protocol";
            ValidationFilterComboBox.ToolTip = "Filter by test status";
            UpdateActionButtons();
            FooterVersionText.Text = $"Raahat VPN {HeaderVersionText.Text}";
        }
        else
        {
            FlowDirection = System.Windows.FlowDirection.RightToLeft;
            Title = $"راحت VPN {HeaderVersionText.Text}";
            AppTitleText.Text = "راحت VPN";
            FileMenuItem.Header = "پرونده";
            ConnectionMenuItem.Header = "اتصال";
            ViewMenuItem.Header = "نمایش";
            HelpMenuItem.Header = "راهنما";
            MenuExitItem.Header = "خروج";
            MenuConnectItem.Header = "اتصال به سرور انتخاب‌شده";
            MenuAutoConnectItem.Header = "اتصال خودکار";
            MenuDisconnectItem.Header = "قطع اتصال";
            MenuRefreshItem.Header = "تازه‌سازی فهرست سرورها";
            MenuServersItem.Header = "سرورها";
            MenuSettingsItem.Header = "تنظیمات";
            MenuLanguageItem.Header = "تغییر زبان به انگلیسی";
            MenuAboutItem.Header = "درباره راحت VPN";
            MenuGitHubItem.Header = "مخزن رسمی در GitHub";
            ProtocolAllItem.Content = "همه پروتکل‌ها";
            ValidationAllItem.Content = "همه سرورها";
            ValidationVerifiedItem.Content = "تأییدشده";
            ValidationPendingItem.Content = "در انتظار آزمون";
            ValidationFailedItem.Content = "ناموفق";
            GeneralSectionTitleText.Text = "تنظیمات عمومی";
            CloseToTrayCheckBox.Content = "با بستن پنجره، راحت VPN در قسمت آیکون‌های کنار ساعت فعال بماند";
            DiagnosticsDescriptionText.Text = "برای بررسی خطاها، گزارش فنی برنامه را بسازید؛ پیکربندی و لینک اشتراک سرورها در آن قرار نمی‌گیرد.";
            ExportDiagnosticsButton.Content = "ساخت گزارش عیب‌یابی";
            if (ServerGrid.ContextMenu is System.Windows.Controls.ContextMenu persianContextMenu &&
                persianContextMenu.Items.Count >= 2)
            {
                ((System.Windows.Controls.MenuItem)persianContextMenu.Items[0]).Header = "اتصال به این سرور";
                ((System.Windows.Controls.MenuItem)persianContextMenu.Items[1]).Header = "کپی میزبان و پورت";
            }
            AppSubtitleText.Text = "پیدا کردن و اتصال به پروفایل‌های عمومی V2Ray";
            LanguageButton.Content = "English";
            ServersTab.Header = "سرورها";
            SettingsTab.Header = "تنظیمات";
            SearchBox.ToolTip = "جست‌وجوی نام پروفایل یا میزبان";
            RefreshButton.Content = "به‌روزرسانی فهرست";
            AutoConnectButton.Content = "اتصال خودکار به بهترین";
            ConnectButton.Content = "اتصال به سرور انتخابی";
            DisconnectButton.Content = "قطع اتصال";
            SettingsTitleText.Text = "تنظیمات برنامه";
            SettingsIntroText.Text = "مدیریت به‌روزرسانی، موتور اتصال و گزینه‌های برنامه.";
            ConnectionLabelText.Text = "وضعیت اتصال";
            ConnectionCaptionText.Text = _isConnected ? "دسترسی اینترنت از داخل تونل VPN تأیید شده است." : "اتصال فقط پس از آزمون اینترنت داخل تونل تأیید می‌شود.";
            QuickConnectTitleText.Text = "اتصال هوشمند";
            QuickConnectDescriptionText.Text = "بهترین گزینهٔ در دسترس به‌صورت خودکار انتخاب می‌شود.";
            UpdateSectionTitleText.Text = "مرکز به‌روزرسانی";
            UpdateDescriptionText.Text = "آخرین نسخه رسمی را دریافت می‌کند، فایل نصب را با SHA-256 بررسی می‌کند و نسخه فعلی را به‌روزرسانی می‌کند.";
            SecurityTitleText.Text = "امنیت و محدودیت‌ها";
            SecurityDescriptionText.Text = "پروفایل‌های عمومی V2Ray را اشخاص ثالث منتشر می‌کنند و پایداری، سرعت یا حریم خصوصی آن‌ها تضمین نمی‌شود. تمام پروفایل‌های یکتای دریافت‌شده در یک فهرست دیده می‌شوند و وضعیت آزمون هر ردیف مشخص است. اتصال خودکار فقط از پروفایل‌های تأییدشده استفاده می‌کند؛ اتصال دستی نیز پیش از اعلام موفقیت با تونل کامل آزمایش می‌شود. برای بانکداری یا اطلاعات محرمانه از پروفایل‌های عمومی استفاده نکنید.";
            GitHubLabelText.Text = "مخزن GitHub برای دریافت به‌روزرسانی";
            AutoRefreshCheckBox.Content = "هنگام اجرای برنامه، فهرست سرورها به‌روزرسانی شود";
            SaveSettingsButton.Content = "ذخیره تنظیمات";
            CheckUpdateButton.Content = "بررسی به‌روزرسانی برنامه";
            EngineTitleText.Text = "موتور تونل sing-box";
            EngineDescText.Text = "موتور رسمی sing-box و درایور امضاشده Wintun به‌صورت خودکار دریافت و با SHA-256 بررسی می‌شوند. پروفایل‌های VLESS، VMess، Trojan و Shadowsocks پشتیبانی می‌شوند.";
            EngineFootnoteText.Text = "تمام پروفایل‌های دریافت‌شده در فهرست باقی می‌مانند و وضعیت آزمونشان مشخص است؛ پروفایل تأییدنشده برای اتصال خودکار استفاده نمی‌شود.";
            ServerValidationHintText.Text = "همه پروفایل‌های یکتا در یک جدول‌اند؛ اتصال خودکار فقط از گزینه‌های تأییدشده استفاده می‌کند.";
            InstallEngineButton.Content = "نصب / به‌روزرسانی موتور sing-box";
            EngineSiteButton.Content = "انتشارهای رسمی sing-box";
            ServerGrid.Columns[0].Header = "نام پروفایل";
            ServerGrid.Columns[1].Header = "میزبان / IP";
            ServerGrid.Columns[2].Header = "پروتکل";
            ServerGrid.Columns[3].Header = "پورت";
            ServerGrid.Columns[4].Header = "تأخیر واقعی";
            ServerGrid.Columns[5].Header = "منبع اشتراک";
            ServerGrid.Columns[6].Header = "آزمون اتصال";
            ConnectionStatusText.Text = _isConnected ? "● متصل" : "● قطع";
            FooterInfoText.Text = "منابع: سابسکریپشن‌های عمومی V2Ray  |  تونل: sing-box / Wintun";
            ProtocolFilterComboBox.ToolTip = "فیلتر بر اساس پروتکل";
            ValidationFilterComboBox.ToolTip = "فیلتر بر اساس وضعیت آزمون";
            UpdateActionButtons();
            FooterVersionText.Text = $"راحت VPN {HeaderVersionText.Text}";
        }

        UpdateTrayLanguage();
        UpdateTrayState();
    }

    private void OnVpnLog(string line) => Dispatcher.BeginInvoke(new Action(() => AppendLog(line)));

    private void AppendLog(string line)
    {
        StartupLog.Write(line);
        FooterStatusText.Text = line.Length > 80 ? line[..80] + "…" : line;
    }

    private void ExportDiagnosticsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var packagePath = DiagnosticsService.CreatePackage();
            FooterStatusText.Text = _isEnglish
                ? "Diagnostic package created."
                : "گزارش عیب‌یابی ساخته شد.";
            MessageBox.Show(this,
                (_isEnglish
                    ? "The diagnostic ZIP was saved here:\n\n"
                    : "فایل گزارش عیب‌یابی در این مسیر ذخیره شد:\n\n") + packagePath +
                (_isEnglish
                    ? "\n\nIt contains app logs and system information, not server configurations or subscription links."
                    : "\n\nاین فایل شامل گزارش برنامه و اطلاعات سیستم است و پیکربندی یا لینک اشتراک سرورها را شامل نمی‌شود."),
                _isEnglish ? "Diagnostic package ready" : "گزارش عیب‌یابی آماده است",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{packagePath}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message,
                _isEnglish ? "Diagnostic export failed" : "ساخت گزارش ناموفق بود",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            StartupLog.Write("Diagnostic package export failed.", ex);
        }
    }

    private void SetConnectionState(bool connected)
    {
        _isConnected = connected;
        ConnectionStatusText.Text = connected
            ? (_isEnglish ? "● Connected" : "● متصل")
            : (_isEnglish ? "● Disconnected" : "● قطع");
        ConnectionCaptionText.Text = connected
            ? (_isEnglish ? "Internet access through the VPN tunnel has been verified." : "دسترسی اینترنت از داخل تونل VPN تأیید شده است.")
            : (_isEnglish ? "The connection is confirmed only after an internet test through the tunnel." : "اتصال فقط پس از آزمون اینترنت داخل تونل تأیید می‌شود.");
        ConnectionStatusText.Foreground = connected
            ? new SolidColorBrush(Color.FromRgb(14, 159, 110))
            : new SolidColorBrush(Color.FromRgb(180, 35, 24));
        UpdateTrayState();
        UpdateActionButtons();
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        if (!string.IsNullOrWhiteSpace(message))
            FooterStatusText.Text = message;
        UpdateActionButtons();
    }

    private void UpdateActionButtons()
    {
        var blocked = _busy || _isConnecting || _isDisconnecting || _shutdownInProgress;
        RefreshButton.IsEnabled = !blocked && !_isConnected;
        ConnectButton.IsEnabled = !blocked && !_isConnected;
        AutoConnectButton.IsEnabled = !blocked && !_isConnected;
        DisconnectButton.IsEnabled = !_isDisconnecting && !_shutdownInProgress &&
            (_isConnecting || (!blocked && _isConnected));
        ConnectButton.Content = _isConnected
            ? (_isEnglish ? "Connected" : "متصل")
            : _isConnecting
                ? (_isEnglish ? "Connecting…" : "در حال اتصال…")
                : (_isEnglish ? "Connect selected" : "اتصال به سرور انتخابی");
        DisconnectButton.Content = _isDisconnecting
            ? (_isEnglish ? "Disconnecting…" : "در حال قطع…")
            : _isConnecting
                ? (_isEnglish ? "Cancel connection" : "لغو اتصال")
                : (_isEnglish ? "Disconnect" : "قطع اتصال");
        MenuConnectItem.IsEnabled = !blocked && !_isConnected && ServerGrid.SelectedItem is VpnServer;
        MenuAutoConnectItem.IsEnabled = !blocked && !_isConnected;
        MenuDisconnectItem.IsEnabled = !_isDisconnecting && !_shutdownInProgress &&
            (_isConnecting || _isConnected);
        MenuRefreshItem.IsEnabled = !blocked && !_isConnected;
        if (ServerGrid.ContextMenu is System.Windows.Controls.ContextMenu contextMenu &&
            contextMenu.Items.Count >= 2)
        {
            if (contextMenu.Items[0] is System.Windows.Controls.MenuItem connectContextItem)
                connectContextItem.IsEnabled = !blocked && !_isConnected && ServerGrid.SelectedItem is VpnServer;
            if (contextMenu.Items[1] is System.Windows.Controls.MenuItem copyContextItem)
                copyContextItem.IsEnabled = ServerGrid.SelectedItem is VpnServer;
        }
        SaveSettingsButton.IsEnabled = !blocked;
        CheckUpdateButton.IsEnabled = !blocked;
        InstallEngineButton.IsEnabled = !blocked;
        UpdateTrayState();
    }

    private void InitializeTrayIcon()
    {
        try
        {
            var executable = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(executable))
                _trayIconImage = Drawing.Icon.ExtractAssociatedIcon(executable);
            _trayIconImage ??= (Drawing.Icon)Drawing.SystemIcons.Application.Clone();

            _trayIcon ??= new Forms.NotifyIcon
            {
                Icon = _trayIconImage,
                Text = "Raahat VPN",
                Visible = true
            };

            _trayMenu = new Forms.ContextMenuStrip
            {
                RightToLeft = _isEnglish ? Forms.RightToLeft.No : Forms.RightToLeft.Yes
            };
            _trayShowItem = new Forms.ToolStripMenuItem();
            _trayShowItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(RestoreWindow));
            _trayConnectItem = new Forms.ToolStripMenuItem();
            _trayConnectItem.Click += async (_, _) => await AutoConnectToBestServerAsync();
            _trayDisconnectItem = new Forms.ToolStripMenuItem();
            _trayDisconnectItem.Click += async (_, _) => await DisconnectVpnAsync();
            _trayExitItem = new Forms.ToolStripMenuItem();
            _trayExitItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(() => { _exitRequested = true; Close(); }));

            _trayMenu.Items.Add(_trayShowItem);
            _trayMenu.Items.Add(new Forms.ToolStripSeparator());
            _trayMenu.Items.Add(_trayConnectItem);
            _trayMenu.Items.Add(_trayDisconnectItem);
            _trayMenu.Items.Add(new Forms.ToolStripSeparator());
            _trayMenu.Items.Add(_trayExitItem);
            _trayMenu.Opening += (_, _) => UpdateTrayState();

            _trayIcon.ContextMenuStrip = _trayMenu;
            _trayIcon.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(RestoreWindow));
            UpdateTrayLanguage();
            UpdateTrayState();
        }
        catch (Exception ex)
        {
            AppendLog("ساخت آیکون سینی ویندوز ناموفق بود: " + ex.Message);
        }
    }

    private void UpdateTrayLanguage()
    {
        if (_trayMenu is not null)
            _trayMenu.RightToLeft = _isEnglish ? Forms.RightToLeft.No : Forms.RightToLeft.Yes;
        if (_trayShowItem is null) return;
        _trayShowItem.Text = _isEnglish ? "Open Raahat VPN" : "نمایش راحت VPN";
        if (_trayConnectItem is not null)
            _trayConnectItem.Text = _isEnglish ? "Connect to best server" : "اتصال خودکار به بهترین سرور";
        if (_trayDisconnectItem is not null)
            _trayDisconnectItem.Text = _isEnglish ? "Disconnect VPN" : "قطع اتصال VPN";
        if (_trayExitItem is not null)
            _trayExitItem.Text = _isEnglish ? "Exit" : "خروج";
    }

    private void UpdateTrayState()
    {
        if (_trayIcon is not null)
        {
            var state = _isDisconnecting ? "Disconnecting" :
                _isConnecting ? "Connecting" : _isConnected ? "Connected" : "Disconnected";
            _trayIcon.Text = $"Raahat VPN - {state}";
        }

        var blocked = _busy || _isConnecting || _isDisconnecting || _shutdownInProgress;
        if (_trayConnectItem is not null)
            _trayConnectItem.Enabled = !blocked && !_isConnected;
        if (_trayDisconnectItem is not null)
        {
            _trayDisconnectItem.Enabled = !_isDisconnecting && !_shutdownInProgress &&
                (_isConnecting || _isConnected);
            _trayDisconnectItem.Text = _isDisconnecting
                ? (_isEnglish ? "Disconnecting…" : "در حال قطع…")
                : _isConnecting
                    ? (_isEnglish ? "Cancel connection" : "لغو اتصال")
                    : (_isEnglish ? "Disconnect VPN" : "قطع اتصال VPN");
        }
    }

    private void RestoreWindow()
    {
        ShowInTaskbar = true;
        if (!IsVisible) Show();
        WindowState = WindowState.Normal;
        Activate();
        Focus();
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;

        // The X button hides the window completely from the taskbar.
        // The app and VPN stay alive in the Windows notification area.
        if (!_exitRequested && _settings.CloseToTray && _trayIcon is not null)
        {
            e.Cancel = true;
            ShowInTaskbar = false;
            Hide();
            _trayIcon.ShowBalloonTip(
                1200, "Raahat VPN",
                _isEnglish
                    ? "Raahat VPN is still running in the notification area."
                    : "راحت VPN در قسمت آیکون‌های کنار ساعت همچنان فعال است.",
                Forms.ToolTipIcon.Info);
            return;
        }

        e.Cancel = true;
        if (_shutdownInProgress) return;

        _shutdownInProgress = true;
        SetBusy(true, "در حال قطع امن VPN و خروج از برنامه…");
        try
        {
            // Always await cleanup, including when the user exits during a handshake.
            await _singBox.DisposeAsync();
        }
        catch (Exception ex)
        {
            AppendLog("خطا هنگام بستن VPN: " + ex.Message);
        }
        finally
        {
            if (_trayIcon is not null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            _trayMenu?.Dispose();
            _trayMenu = null;
            _trayIconImage?.Dispose();
            _trayIconImage = null;
            _allowClose = true;
            Close();
        }
    }
}
