# Changelog

## 0.0.6 — Multi-source directory and connection reliability

- Query the official VPN Gate API plus GitHub/CDN mirrors concurrently, so blocked or unreachable directory hosts can fall back to other delivery paths.
- Merge mirror results into one list and deduplicate by IP, port, and transport; retain genuinely different endpoint paths.
- Track and display source provenance for each deduplicated endpoint.
- Prefer TCP/443, then TCP/80 and other available transports in automatic selection; increase attempts from three to eight candidates.
- Verify actual HTTPS reachability through the tunnel after OpenVPN reports a completed handshake.
- Preserve safe IPv4 DNS entries from relay profiles and add fallback resolvers when the profile has none.
- Explicitly document that directory mirrors are not new relay networks, and that OpenVPN on TCP/443 is not HTTPS camouflage or a guarantee of operation in Iran.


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
