# Build status — v0.2.0

## Current branch

- Branch: `xray-subscription-engine`
- Base: `main` (existing v0.1.4 release)
- Status: implementation committed to the feature branch; Windows CI and actual network tests are required before treating this as a release.

## Implemented in source

- Unified subscription ingestion from two public V2Ray-compatible feeds and CDN mirrors.
- One combined server collection and one WPF server table; complete duplicate configurations collapse into one row and source names are retained.
- Parsers for VLESS (TLS/REALITY), VMess, Trojan and Shadowsocks.
- sing-box Windows x64 runtime bootstrap with GitHub release SHA-256 verification.
- Wintun 0.14.1 download from the official source plus a checksum-verified mirror; the official archive SHA-256 is pinned.
- Full-device Wintun TUN configuration, temporary loopback proxy tests and HTTPS connectivity checks.
- Updated UI, updater version, installer cleanup and Windows CI/release workflows.
- Parser regression suite and actual sing-box config validation for all supported sample profiles in both proxy and TUN modes.

## Checks

- Static C# delimiter and XAML event-handler checks: passed in the editing environment.
- .NET/WPF compilation: must be confirmed by the Windows CI workflow.
- sing-box config validation: runs as part of the Windows CI test project after downloading the official runtime.
- Installer compilation and WPF startup smoke test: run by Windows CI.
- Real connection through public profiles on the user's Windows machine and ISP: not yet tested.

## Release gate

Do not publish a release until Windows CI is green. CI cannot guarantee that public servers remain available or that a particular Iranian ISP can reach them; those require live testing from that network.
