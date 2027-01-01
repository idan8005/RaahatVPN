# Build status — Raahat VPN 0.2.x

## Existing release

- Latest published release at the time of this update: `v0.2.5`.
- The V2Ray-compatible engine migration was merged into `main` on 2027-01-01.
- Windows CI and the Windows release workflow completed successfully for the merged engine release.
- The installed application and release installer are available from GitHub Releases.

## Current change

- Branch: `show-all-profiles-in-one-list`
- Purpose: keep every unique profile received from the feeds visible in one WPF table, rather than displaying only the 48 automatically tested candidates.
- The first 48 interleaved profiles are tested automatically during refresh to keep the operation responsive.
- Remaining rows stay visible with an explicit "waiting for test" status.
- Auto-connect uses only profiles that passed the HTTPS proxy test.
- Manual connection of any row performs a full-tunnel validation before the app reports Connected.
- Failed full-tunnel attempts update the row status instead of deleting the profile from the unified list.

## Existing verified checks

- Previous Windows CI: green.
- Previous release workflow: green; self-contained WPF application, startup smoke test and Inno Setup installer completed.
- Subscription parser and sing-box configuration tests passed in the previous release workflow.
- Current change still requires its own Windows CI run before merge/release.

## Network limitation

GitHub Actions can validate compilation, startup and sing-box configuration parsing. It cannot certify that a public server is reachable from every Iranian ISP or remains available over time. Actual access must be tested on the user's own network.
