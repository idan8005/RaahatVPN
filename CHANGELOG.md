# Changelog

## 0.1.4 — Connection fixes, faster checks and tray-only close

- Fix the validation credential file so the VPN Gate username and password are written on separate lines; the earlier escaped literal could cause authentication checks to reject every relay.
- Fetch directory mirrors concurrently and stop after the first valid response instead of waiting for all mirrors; cap the source request timeout at seven seconds.
- Test only the top 12 ranked OpenVPN candidates concurrently, with a 4.5-second per-server deadline.
- Stop isolated probe processes immediately after the test; they use `dev null` and `route-nopull`, so they do not own system routes.
- Limit Auto Connect to four candidates with a 10-second overall connection deadline for each candidate.
- Verify internet access through three HTTPS endpoints concurrently, rather than waiting for them one by one.
- Use known DNS resolvers inside the full tunnel instead of trusting DNS values supplied by anonymous public relays.
- Clicking X now hides the window from the taskbar and leaves the app only in the Windows notification area. Double-click the tray icon to restore it; use the tray menu for full exit.
- Update application, installer and updater metadata to 0.1.4.


## 0.0.8 — Fresh server validation and exhaustive automatic connect

- Clicking the window close button now minimizes the window while keeping its taskbar button and tray icon alive; explicit tray Exit performs full disconnect and shutdown.
- Every server refresh requests a fresh upstream directory snapshot with cache-busting and no-cache headers.
- Replace TCP/ICMP-only visibility with a real OpenVPN TLS/authentication handshake check using `dev null` and `route-nopull`, so list validation does not alter the Windows default route or DNS.
- Remove endpoints that fail OpenVPN validation before showing the server list.
- Re-run directory discovery and validation on every Auto Connect request.
- Try every validated server in ranked order rather than stopping after the first eight; apply a bounded per-server connection timeout and check internet reachability through the established tunnel.
- Remove servers from the current list after full tunnel/internet verification fails.
- Increment app, updater and installer version to 0.0.8.



## 0.0.7 — Reliable disconnect, taskbar identity and tray controls

- Set the Raahat logo as the WPF window/taskbar icon and explicitly keep the main window visible in the Windows taskbar.
- Add a Windows notification-area icon with double-click restore and a right-click menu for open, connect-to-best, disconnect and exit.
- Keep minimize behavior standard: the application remains available as a taskbar button; closing via X or tray Exit performs a full orderly shutdown.
- Add a password-protected OpenVPN management endpoint bound only to 127.0.0.1, using a random per-session password and ephemeral local port.
- Request OpenVPN SIGTERM through its management interface and wait for it to exit cleanly before falling back to force-stop.
- Allow a disconnect request to cancel an in-progress connection attempt immediately.
- Await process termination and session-file cleanup before reconnect or application exit.
- Increment app, updater and installer version to 0.0.7.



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
