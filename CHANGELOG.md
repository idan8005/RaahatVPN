# Changelog

## 0.2.x — One-table visibility update

- Keep all unique profiles retrieved from the configured subscriptions in one table, including failed and not-yet-tested profiles.
- Automatically test the first 48 interleaved profiles during refresh.
- Restrict automatic connection to profiles that passed the HTTPS proxy test.
- Keep rows visible after a full-tunnel failure and update their status instead of removing them.

## 0.2.0 — V2Ray-compatible engine

- Replaced VPN Gate / OpenVPN discovery with public V2Ray subscription feeds.
- Added one unified list that combines all feeds and CDN mirrors, deduplicates full profile configurations, and retains source names per row.
- Added VLESS (TLS/REALITY), VMess, Trojan and Shadowsocks share-link parsing.
- Added official sing-box Windows x64 runtime download with GitHub SHA-256 verification.
- Added official Wintun 0.14.1 download with SHA-256 verification for the Windows TUN adapter. Wintun is a driver only; WireGuard protocol is not used.
- Added loopback-only proxy-based HTTPS validation for candidates; no port-only or ping-only success.
- Added full-tunnel HTTPS validation and best-effort public-IP comparison on connect.
- Updated the server list UI for subscription profile metadata and real test results.
- Added parser/configuration regression tests to Windows CI and release builds.
- Preserved the Persian/English UI, system tray behavior and GitHub installer updater.

Known limitations:
- Public feeds and servers may become unavailable without notice.
- Only TCP, WebSocket, gRPC, HTTP and HTTPUpgrade transports are accepted in this release.
- Full-device TUN is included; per-app split tunneling and an independently configurable kill switch are not included.
- Live connectivity still depends on the user's ISP and network. CI can validate software and build checks, but cannot certify every Iranian carrier.
