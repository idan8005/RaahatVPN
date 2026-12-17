# Changelog

## 0.0.3 — Complete source and release pipeline

- Added the actual WPF application source, application manifest, project file, Persian/English UI, server list, search, settings, and app icon.
- Implemented VPN Gate CSV/API relay discovery and parsing, including filtering malformed or unsupported OpenVPN profiles.
- Corrected the VPN Gate advertised speed conversion to interpret the API value as bits per second (bps).
- Added TCP and ICMP probes with bounded concurrency and per-server probe status.
- Added a manual OpenVPN connect/disconnect integration with a 45-second handshake timeout, limited profile directives, inline certificate preservation, temporary auth/config files, and cleanup.
- Added automatic selection of up to three candidates, prioritizing measured reachability/latency and then advertised speed and source score.
- Added GitHub Releases checking, strict release-path asset checks, installer download limits, and SHA-256 verification.
- Added a one-click Windows Git/GitHub CLI setup script, local build script, release-tag script, Inno Setup installer, Windows CI, and release workflow.
- Documented limitations: volunteer relays, source-reported speeds, no full kill switch, and no guaranteed IPv6 leak protection.

## 0.0.2 — Earlier incomplete source package

- Prior package was missing the application source and referenced scripts; version 0.0.3 replaces it with a complete source tree.
