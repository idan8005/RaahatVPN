# Raahat VPN — Rust Core

**Version:** 1.0.0-alpha.1  
**Status:** early development; not a production VPN client yet.

Raahat VPN is open-source and self-hosted. The design separates the fast native WireGuard path from optional DPI-resistance transports. No mode is claimed to be undetectable.

## First implementation slice

- Shared Rust core with configuration, identity, routing, transport and privacy policies.
- X25519 key generation using BoringTun's key types; private key objects zeroize on drop and are never printed by `raahatctl keygen`.
- Userspace WireGuard packet-processing wrapper using Cloudflare BoringTun 0.7.1. Platform TUN/UDP adapters are not connected yet.
- Validation that prevents falsely labelling WireGuard or Shadowsocks 2022 as ML-KEM hybrid.
- Ubuntu/Debian WireGuard bootstrap with nftables, Unbound DNS-over-TLS forwarding, IPv6 routed into tunnel but not forwarded publicly, optional BBR.
- Unit tests for key handling, config validation, routing and transport policy.

## Architecture

- **Fast mode:** WireGuard; BoringTun userspace library on client, Linux kernel WireGuard on server.
- **Stealth mode:** separate transport adapter based on maintained sing-box/Xray components: VLESS + REALITY (X25519 + ML-KEM-768 only if both exact versions negotiate it) or Shadowsocks 2022. These are alternative transport engines, not fake wrappers around a WireGuard handshake.
- **Shared policy:** routing, DNS, privacy defaults and configuration live in Rust.
- **Platform adapters:** Windows Wintun/WFP; macOS/iOS NetworkExtension; Linux TUN/nftables; Android VpnService. Flutter UI is planned.

## Build

Install stable Rust using rustup:

```bash
cargo fmt --all -- --check
cargo test --workspace
cargo clippy --workspace --all-targets -- -D warnings
cargo run -p raahatctl -- keygen --output-dir ./local-keys
cargo run -p raahatctl -- validate-server --config config/server.example.toml
```

The sample configuration contains a placeholder public key and will be rejected until replaced by a real base64 32-byte public key.

## First WireGuard server

On a clean Ubuntu/Debian VPS:

```bash
curl -fsSL https://raw.githubusercontent.com/idan8005/RaahatVPN/v2-rust-core/deploy/install-server.sh -o install-raahat.sh
sudo bash install-raahat.sh
```

The script asks for a public hostname/IP and UDP port, creates `/root/raahat-client.conf`, and displays a QR containing a client private key. Treat that QR as a secret. Open the UDP port in the VPS security group and review existing firewall rules before using a host with other services.

This first installer is WireGuard-only. It does not install VLESS/REALITY or Shadowsocks.

## Threat model and current limitations

The shared core defaults to no traffic/DNS/endpoint logs and no telemetry. This does not control logs held by the VPS provider, OS, hypervisor, DNS resolver or destination service. The ISP can still observe endpoint IP, timing and volume; DPI, active probing, traffic correlation and IP blocking can still identify or block a tunnel. Shadowsocks 2022 uses a PSK and does not provide forward secrecy. VLESS PQ mode is only PQ-hybrid when the negotiated transport explicitly uses X25519MLKEM768.

The alpha has no connected TUN adapter, no platform Kill Switch, no cross-platform GUI and no stealth transport sidecar. Domain routing is best-effort; apps with hard-coded DoH, ECH or direct IPs can bypass it. iOS app-scoped VPN policies differ from Android's user-selectable per-app list. Do not use this alpha as a leak-proof production VPN.

## Performance testing

No speed or CPU figures are claimed yet. Compare direct, WireGuard and OpenVPN on the same client/VPS/region/MTU with three 60-second iperf3 runs, 100 RTT probes, UDP loss/jitter and pidstat CPU sampling. Add VLESS/REALITY and Shadowsocks once their adapters are integrated. Record OpenVPN DCO status.
