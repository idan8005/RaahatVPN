# Changelog

## Upcoming — Installer and connection reliability hotfix

- Fix the Finish-page launch failure (Windows error 740) by starting the administrator-required app with the elevated installer token.
- Add a CI regression gate for the Inno Setup post-install elevation contract.
- Increase the automatic connection candidate pool to ten verified profiles, ordered by measured latency.
- Shorten the per-profile automatic connection timeout to keep fallback attempts bounded.
- Mark a manually cancelled connection attempt explicitly instead of leaving the row in a stale "connecting" state.
- Add a diagnostic ZIP export with application logs and system metadata; server profiles and subscription URLs are not packaged.
- Synchronize and rotate logs to keep diagnostics bounded.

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
## Upcoming — Windows-standard UI and interactions

- Added File, Connection, View and Help menus with keyboard navigation and shortcuts.
- Added protocol and test-status filtering to the single unified server table.
- Added double-click connect and a server context menu for connect/copy-host actions.
- Added a persisted close-to-notification-area preference, enabled by default.
- Made connection/cancellation labels and action availability reflect the current lifecycle state.
- Corrected help text so it no longer suggests that untested profiles are hidden.
- Documented the Windows UI acceptance contract in `UI-STANDARDS.md`.
