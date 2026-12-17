using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RaahatVPN.Models;

public sealed class VpnServer : INotifyPropertyChanged
{
    private string _probeStatus = "بررسی نشده";
    private int? _measuredLatencyMs;
    private bool _isReachable;

    public string HostName { get; init; } = "";
    public string IpAddress { get; init; } = "";
    public string Country { get; init; } = "";
    public string CountryCode { get; init; } = "";
    public long Score { get; init; }
    public long? SourcePingMs { get; init; }
    public long SpeedBitsPerSecond { get; init; }
    public int Sessions { get; init; }
    public long UptimeMilliseconds { get; init; }
    public string Protocol { get; init; } = "udp";
    public int Port { get; init; }
    public string ConfigBase64 { get; init; } = "";

    public string DisplayName => string.IsNullOrWhiteSpace(HostName) ? IpAddress : HostName;
    public string SpeedText => FormatSpeed(SpeedBitsPerSecond);
    public string SourcePingText => SourcePingMs.HasValue ? $"{SourcePingMs.Value} ms" : "—";
    public string MeasuredLatencyText => MeasuredLatencyMs.HasValue ? $"{MeasuredLatencyMs.Value} ms" : "—";
    public string SessionsText => Sessions.ToString("N0");
    public string ScoreText => Score.ToString("N0");
    public string UptimeText => TimeSpan.FromMilliseconds(Math.Max(0, UptimeMilliseconds)).TotalDays >= 1
        ? $"{TimeSpan.FromMilliseconds(UptimeMilliseconds).TotalDays:0.0} روز"
        : $"{TimeSpan.FromMilliseconds(Math.Max(0, UptimeMilliseconds)):hh\\:mm}";

    public string ProbeStatus
    {
        get => _probeStatus;
        set { _probeStatus = value; OnPropertyChanged(); }
    }

    public int? MeasuredLatencyMs
    {
        get => _measuredLatencyMs;
        set { _measuredLatencyMs = value; OnPropertyChanged(); OnPropertyChanged(nameof(MeasuredLatencyText)); }
    }

    public bool IsReachable
    {
        get => _isReachable;
        set { _isReachable = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static string FormatSpeed(long bitsPerSecond)
    {
        if (bitsPerSecond <= 0) return "نامشخص";
        double mbps = bitsPerSecond / 1_000_000d;
        return mbps >= 1 ? $"{mbps:0.##} Mbps" : $"{mbps * 1000:0} Kbps";
    }
}
