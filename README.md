# Raahat VPN 0.0.3

Raahat VPN is a free Windows WPF client that discovers public VPN Gate relays, probes endpoints, and connects through OpenVPN Community. WireGuard is not used.

## Features

- Live VPN Gate public relay discovery.
- Country, hostname, IP, protocol, port, source ping, measured TCP/ICMP latency, advertised speed, session count, uptime, and source score.
- Manual selection and automatic mode that tries up to three ranked candidates and only reports success after the OpenVPN connection handshake completes.
- Persian and English UI.
- GitHub Releases update check, installer download, and SHA-256 verification.
- GitHub Actions CI and tagged-release installer pipeline.
- Self-contained win-x64 publishing; users do not need to install the .NET runtime separately.

## Requirements

- Windows 10/11 x64.
- OpenVPN Community installed. The app looks for `openvpn.exe` in the standard Program Files locations.
- The application requests administrator privileges because it creates a system VPN tunnel and changes Windows network routes.
- The Settings page can invoke winget to install the OpenVPN package. winget package catalog updates may lag behind the official upstream release; see https://community.openvpn.net/Downloads for the current official download.

The project targets .NET 11, the newest .NET release as of December 2026. It is an STS release; .NET 10 remains the LTS alternative. OpenVPN 2.7.10 was listed as the latest stable release on 18 December 2026.

## First GitHub setup

1. Extract the source ZIP on Windows.
2. Double-click `Setup-GitHub.cmd`.
3. If needed, the script installs Git and GitHub CLI with winget.
4. Complete the GitHub CLI browser login.
5. The script creates a public `RaahatVPN` repository under the authenticated account if it does not exist, pushes the source, and pushes tag `v0.0.3`.
6. GitHub Actions builds `RaahatVPN-Setup.exe` and its `.sha256` checksum and publishes a Release.

The script never force-pushes. It stops if the remote contains unrelated history rather than overwriting it.

## Build locally

Install the .NET 11 SDK and Inno Setup 6, then run:

```powershell
.\scripts\Build-Local.ps1 -BuildInstaller
```

## Publish a future version

```powershell
.\scripts\Publish-Release.ps1 -Version 0.0.4
```

This updates project version metadata, commits, tags, and pushes. GitHub Actions builds and publishes the installer.

## Notes and limitations

VPN Gate relays are operated by volunteers. Their speed, availability, ownership, and logging policies are not guaranteed. The displayed speed is source-reported, not an in-tunnel throughput test. TCP/ICMP reachability does not guarantee a successful VPN handshake. This version does not implement a full kill switch or guaranteed IPv6 leak protection. Do not use public relays for sensitive or confidential activity.

The application sanitizes public profiles, uses VPN Gate's generic `vpn` credentials without saving them in settings, and removes temporary session files after disconnect/failure. The updater requires the installer and SHA-256 assets to be hosted under the configured GitHub repository's Release path. The checksum is downloaded from the same Release; it detects corruption but is not a substitute for an independently trusted publisher signature.

## Delivery verification

This source package includes the WPF application, project files, logo, relay discovery and probing, OpenVPN process integration, updater, Inno Setup definition, GitHub setup scripts, and CI/release workflows. The current build environment did not include Windows or the .NET SDK, so a Windows executable/installer could not be compiled here. Run the first GitHub setup to trigger the Windows runner and verify the generated installer on a real Windows machine before considering the release production-ready.
