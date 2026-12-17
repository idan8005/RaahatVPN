# Architecture — Raahat VPN 1.0.0-alpha.1

## Product boundaries

The project is split into a shared Rust core, privileged per-platform network adapters, transport engines, and a user interface. UI code must never own firewall policy or private-key lifecycle.

- Flutter UI calls a narrow Rust FFI or command API.
- Rust core owns identity, configuration validation, route policy, DNS policy, privacy defaults and transport selection.
- WireGuard engine uses BoringTun for userspace packet processing.
- Platform adapters provide TUN devices, UDP sockets, firewall enforcement and lifecycle.
- A separate stealth transport adapter is planned for VLESS + REALITY or Shadowsocks 2022.

## Language choice

Rust is used for shared policy and packet-processing logic because its ownership model and secret-aware types help constrain key lifetimes. BoringTun supplies a userspace WireGuard protocol implementation, but not every OS TUN device, UDP lifecycle, firewall or UI.

The first server data plane uses Linux kernel WireGuard for throughput and operational simplicity. Flutter/Dart is the planned shared UI. Native platform services remain responsible for privileged networking.

## Transport modes are alternatives

### Fast mode

Client IP packet -> OS TUN -> BoringTun -> UDP -> Linux kernel WireGuard -> forwarding/NAT -> Internet.

WireGuard is authenticated and encrypted, but its UDP handshake and packet patterns are not designed to resemble ordinary HTTPS. Do not describe raw WireGuard as DPI-invisible.

### Stealth mode

A separate transport engine is planned:
- VLESS + REALITY, with a hybrid X25519MLKEM768 handshake only when the exact client and server versions negotiate it.
- Shadowsocks 2022 as an alternative PSK-based AEAD proxy.

These are separate transports under the same application policy. Do not pretend that wrapping a WireGuard packet in a proxy makes the system interoperable WireGuard or that changing a config label adds REALITY.

## Platform boundaries

| Platform | Tunnel interface | Kill Switch / enforcement | App split tunneling |
|---|---|---|---|
| Windows | Wintun | Windows Filtering Platform rules | process/application filters |
| macOS | NetworkExtension | packet tunnel and system policies | managed/per-app platform-specific routing |
| Linux | /dev/net/tun | nftables default-deny | cgroups or network namespaces |
| Android | VpnService | always-on and block-without-VPN where available | VpnService allowed/disallowed app list |
| iOS | NEPacketTunnelProvider | NetworkExtension policies | constrained by Apple's managed/MDM model |

The shared core can validate a route policy, but only the OS adapter can enforce it. The UI must display platform limitations instead of promising unsupported features.

## Split tunneling

IP/CIDR routes are the reliable base. App routing requires platform app identities. Domain routing is best-effort: it needs DNS visibility and a DNS-to-route cache, and can be bypassed by hard-coded DoH, embedded resolvers, ECH, direct IP connections or apps that do not use the system resolver.

## Kill Switch state machine

A production client must install deny-by-default rules before changing system routes:
1. Resolve and pin the VPN server endpoint.
2. Install firewall rules allowing only loopback, essential bootstrap traffic and the VPN endpoint outside the tunnel.
3. Create TUN and DNS policy.
4. Start the tunnel and verify an authenticated peer handshake.
5. Switch default routes to the tunnel.
6. On disconnect, crash, sleep/resume or interface loss, keep deny rules active until a clean teardown or confirmed reconnect.

A route-only implementation is not a Kill Switch. IPv4, IPv6, DNS, DHCP, captive portal, suspend/resume and app-crash paths all require tests.

## Current alpha boundary

This branch contains the shared Rust foundation, configuration and policy validation, a BoringTun packet-processing wrapper, a CLI key generator and an initial WireGuard-only server bootstrap. It does not yet contain platform TUN adapters, native Kill Switches, DNS client interception, stealth sidecars, mobile extensions or a GUI.
