using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace RaahatVPN.Models;

public sealed class VpnServer : INotifyPropertyChanged
{
    private string _probeStatus = "بررسی نشده";
    private int? _measuredLatencyMs;
    private bool _isReachable;

    public string Name { get; init; } = "";
    public string HostName => Name;
    public string IpAddress { get; init; } = "";
    public string Country { get; init; } = "";
    public string CountryCode { get; init; } = "";
    public string Protocol { get; init; } = "";
    public int Port { get; init; }
    public string Source { get; init; } = "";
    public string SourceUrl { get; init; } = "";
    public string Identity { get; init; } = "";
    public JsonObject Outbound { get; init; } = new();

    public long Score { get; init; }
    public long? SourcePingMs { get; init; }
    public long SpeedBitsPerSecond { get; init; }
    public int Sessions { get; init; }
    public long UptimeMilliseconds { get; init; }

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? IpAddress : Name;
    public string SourcesText => Source;
    public string SpeedText => SpeedBitsPerSecond <= 0 ? "—" : $"{SpeedBitsPerSecond / 1_000_000d:0.##} Mbps";
    public string SourcePingText => SourcePingMs.HasValue ? $"{SourcePingMs.Value} ms" : "—";
    public string MeasuredLatencyText => MeasuredLatencyMs.HasValue ? $"{MeasuredLatencyMs.Value} ms" : "—";
    public string SessionsText => Sessions.ToString("N0");
    public string ScoreText => Score.ToString("N0");
    public string UptimeText => "—";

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
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
