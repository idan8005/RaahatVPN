# Raahat VPN 0.2.0

Raahat VPN is a Windows desktop client for public V2Ray-compatible profiles. It uses the official sing-box core for protocol handling and the signed Wintun TUN driver for full-device routing. It does **not** use the WireGuard VPN protocol.

## Supported profiles

- VLESS, including TLS and REALITY (Vision flow when supplied)
- VMess
- Trojan
- Shadowsocks

Supported transports in this release: raw TCP, WebSocket, gRPC, HTTP and HTTPUpgrade. Unsupported transports are skipped rather than silently downgraded.

## One unified server list

The app fetches public subscriptions from multiple sources and CDN mirrors, combines all parsed profiles into one collection, removes exact duplicate configurations, and displays them in one server table. Profiles found through more than one source appear once, with the source names recorded on that same row. There are no separate lists or tabs per subscription.

Sources currently include:

- `morpheusadam/v2ray-config` — `verified-iran.txt`
- `miladtahanian/Config-Collector` — `mixed_iran.txt`
- jsDelivr mirrors of both feeds

These are third-party public feeds. They can change, disappear, be blocked, or contain stale profiles.

## Real profile testing

A profile is not treated as working merely because a port responds. For each candidate the app:

1. Builds a temporary sing-box configuration.
2. Runs sing-box's own configuration check.
3. Starts a temporary loopback-only mixed proxy.
4. Sends a real HTTPS request through that proxy.
5. Keeps every unique profile in the same table and updates its test status. The first 48 profiles are tested automatically during refresh; the remaining rows stay visible as "waiting for test". Auto-connect uses only profiles that passed the HTTPS test. A pending profile can still be selected manually and is checked again through a full tunnel.

All received profiles (up to the subscription parser's safety limit) remain visible in that one table, including rows that failed or have not yet been tested. Refresh automatically tests the first 48 interleaved candidates to keep the app responsive. Auto-connect uses only verified rows; manual connection performs a full-tunnel check even for an untested row.

Connection performs a separate full-tunnel check after sing-box starts. HTTPS reachability is tested through the system TUN route and the public IP is compared with the pre-connection IP when the baseline is available.

## Runtime and security

- The app downloads the official sing-box Windows x64 release and checks the SHA-256 digest published by GitHub.
- It downloads the official Wintun 0.14.1 archive and checks its published SHA-256 before extracting the x64 DLL.
- The app must run elevated to create a Windows TUN interface and install routes.
- Upstream license files are retained beside the downloaded runtime when included in the archives.
- Closing the window hides the app in the Windows notification area; Exit remains available from the tray menu.
- The in-app updater downloads the GitHub Release installer and verifies its SHA-256 file before launching it.

Wintun is used only as a Windows layer-3 TUN driver. Raahat VPN does not create a WireGuard tunnel.

## Limitations

Public profiles are operated by third parties. Their uptime, speed, ownership, logging and privacy practices are not guaranteed. A successful test from one network does not prove that a profile will work on every ISP or under every filtering policy. The app does not promise DPI bypass, anonymity or a stable free service. Do not use public profiles for banking, work secrets or confidential information.

This release uses a full-device TUN. Per-application split tunneling and a separately configurable kill switch are not included in 0.2.0. Test on a non-critical Windows machine first and keep a way to restore network connectivity.

## Build

Requirements: Windows 10/11 x64 and .NET 11 SDK.

```powershell
.\scripts\Build-Local.ps1 -BuildInstaller
```

Windows GitHub Actions builds the self-contained WPF app and installer. Parser/configuration regression tests run before packaging.

Repository: https://github.com/idan8005/RaahatVPN

## Standard Windows navigation and server controls

The Windows interface uses the native title bar and application icon, a File / Connection / View / Help menu, Servers and Settings tabs, and a persistent status footer. The server table supports text search, protocol and test-status filters, sortable columns, double-click connection, and a right-click menu to connect or copy the host and port. F5 refreshes the list; Ctrl+1 and Ctrl+2 switch tabs; Ctrl+Enter starts automatic connection; Enter connects the selected row when the table is focused; Esc cancels or disconnects. Closing the window can keep Raahat VPN running in the notification area; this preference is enabled by default and can be changed in Settings.

The full acceptance contract is documented in [UI-STANDARDS.md](UI-STANDARDS.md). The interface does not claim that a profile is working until its relevant HTTPS and tunnel checks succeed.
