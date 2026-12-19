# Cross-platform client adapter status

## Implementation order

1. Windows: Wintun interface, Windows Filtering Platform Kill Switch, routing/DNS service and desktop UI.
2. Linux: /dev/net/tun, nftables default-deny rules, systemd lifecycle and UI.
3. macOS: NetworkExtension packet-tunnel extension and UI.
4. Android: Kotlin VpnService wrapper, app allow/deny list and always-on/lockdown integration.
5. iOS: Swift NEPacketTunnelProvider extension, NetworkExtension entitlement and supported on-demand/managed routing.

The shared Rust core is intended to be the source of truth for identity, configuration validation, route policy and transport selection. Platform services own privileged network operations.

## Current status

The alpha includes a Rust core and a BoringTun packet-processing wrapper only. It does not yet create a TUN device, route packets, install a client Kill Switch, intercept DNS, or display a GUI. No Windows, macOS, Linux, Android or iOS client can be considered usable yet.

## Platform constraints

- Android VpnService requires explicit user authorization. Always-on and block-without-VPN behavior depends on Android version and system settings.
- iOS per-app VPN is not identical to Android consumer app inclusion/exclusion. Apple's app-scoped rules are constrained by NetworkExtension entitlements and managed/MDM configuration in applicable scenarios.
- Apple NetworkExtension packet tunnels require the correct entitlement and a separate extension target.
- Windows Kill Switch must use WFP enforcement and survive application crashes. A route table entry alone is not sufficient.
- Linux app routing generally needs cgroups, network namespaces or carefully managed packet marks; one global TUN does not identify every process by itself.
