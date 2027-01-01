# Raahat VPN — Windows UI and interaction standards

This document defines the acceptance contract for the Windows desktop shell. A control is not considered complete unless its action is implemented, its enabled state reflects the connection lifecycle, and both Persian and English labels are maintained.

## Application frame

- Keep the native Windows title bar, system caption buttons, resize behavior and application icon.
- Show the running window in the Windows taskbar. Closing the window hides it from the taskbar and keeps the tray icon available when **Close to tray** is enabled.
- The tray menu must provide restore, connect, disconnect/cancel and exit actions. Exit must stop the tunnel and release its resources before the process closes.
- Show the current application version in the title/header and footer.
- Keep a consistent header, content area and status footer. The footer reports actionable status rather than decorative or stale text.

## Navigation and menus

- Provide File, Connection, View and Help menus.
- Keep the Servers and Settings tabs keyboard-accessible.
- Support F5 to refresh, Ctrl+1/Ctrl+2 to switch tabs, Ctrl+Enter for automatic connection, Enter to connect the selected row when the server grid has focus, and Esc to cancel/disconnect.
- Every menu item must have a real handler and must be disabled when the corresponding action is unavailable.

## Connection lifecycle

- Never report Connected until a real HTTPS request has succeeded through the full tunnel.
- Auto-connect may select only profiles that passed the proxy test. Manual connection must validate the selected profile through the full tunnel before reporting success.
- While connecting, prevent duplicate connect operations but keep Cancel available.
- Disconnect/cancel must stop the active attempt, tear down sing-box, restore routing/DNS state and report any cleanup failure.
- On failure or cancellation, return the UI to a consistent disconnected state and retain the server row with its updated test status.
- Keep the UI responsive while network operations run; await asynchronous operations and surface errors to the user.

## Unified server list

- Keep all unique profiles from all feeds in one collection and one table; do not create per-source lists.
- Provide text search, protocol and test-status filters, sortable columns, double-click connect, and a row context menu for connect/copy-host actions.
- Distinguish verified, waiting and failed rows. A waiting or failed row must never be described as verified.
- Keep untested and failed profiles visible. Do not delete a row just because a test or connection attempt failed.

## Settings

- Persist the update repository, language, refresh-on-start option and close-to-tray preference.
- The close-to-tray preference defaults to enabled to preserve the expected VPN-client behavior.
- Settings controls must explain their effect and persist through the Save settings action. Language switching is saved immediately.

## Code and release quality gates

- Keep subscription parsing, runtime installation, connection management and update/download logic in services, not in XAML event handlers.
- Event handlers should validate the UI selection, delegate to the relevant operation and update presentation state; do not duplicate transport logic.
- Use cancellation and deterministic disposal for process, tunnel, tray and temporary-file resources.
- Do not silently downgrade unsupported protocols/transports or claim reachability from a port check alone.
- Build the WPF app, run parser/configuration regression tests, run the Windows startup smoke test and build the installer in CI before publishing.
- Manual acceptance on Windows must cover taskbar/tray restore and exit, both languages, keyboard shortcuts, filtering/sorting, connect/cancel/disconnect, and recovery after a failed tunnel attempt.

## Current implementation note

The window still owns some orchestration and presentation event handlers in its code-behind. This UI pass makes the visible controls functional and formalizes the acceptance contract; a full MVVM/view-model decomposition remains a separate architecture task and must not be represented as completed until its tests and review are in place.
