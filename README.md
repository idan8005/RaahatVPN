# Raahat VPN — Rust Core

**Version:** 1.0.0-alpha.1  
**Branch:** `v2-rust-core`  
**Status:** early development; not a production VPN client yet.

Raahat VPN is an open-source, self-hosted VPN project. It separates the fast native WireGuard path from optional DPI-resistance transports. No mode is claimed to be undetectable.

## Architecture decisions

- **Fast mode:** standard WireGuard. BoringTun 0.7.1 provides userspace packet processing in the Rust client core; the first server path uses Linux kernel WireGuard.
- **Stealth mode:** a separate transport engine is planned for VLESS + REALITY, or Shadowsocks 2022. These are alternative transports, not fake wrappers around WireGuard.
- **Post-quantum hybrid:** X25519 + ML-KEM-768 may be enabled only when the exact selected transport client and server versions negotiate the standardized hybrid group. WireGuard's PSK is not a KEM; Shadowsocks 2022 uses a provisioned PSK and does not negotiate ML-KEM.
- **Shared implementation:** Rust handles identity, configuration validation, routing policy, transport policy and privacy defaults. UI is planned in Flutter; privileged networking remains native per platform.

## First implementation slice

- Rust workspace and shared core.
- X25519 key generation/loading, redacted debug output and zeroizing secret handling.
- BoringTun WireGuard packet-processing wrapper. Platform TUN/UDP adapters are not yet connected.
- Server configuration validation, route-policy validation and privacy-policy defaults.
- CLI key generator and server configuration validator.
- Ubuntu/Debian WireGuard-only bootstrap script using nftables, Unbound DNS-over-TLS forwarding and BBR when the kernel supports it.
- Unit tests for identity, configuration, routing, transport-policy and privacy defaults.

## Build and test the Rust workspace

Install stable Rust with rustup, then run:

~~~bash
cargo fmt --all -- --check
cargo test --workspace
cargo clippy --workspace --all-targets -- -D warnings
cargo run -p raahatctl -- keygen --output-dir ./local-keys
cargo run -p raahatctl -- validate-server --config config/server.example.toml
~~~

The example config contains a placeholder public key and is intentionally rejected until replaced with a real base64-encoded, non-zero 32-byte public key.

## Install the first WireGuard server

Run only on a clean Ubuntu or Debian VPS that you administer. The script changes networking/firewall configuration and requires root:

~~~bash
curl -fsSL https://raw.githubusercontent.com/idan8005/RaahatVPN/v2-rust-core/deploy/install-server.sh -o install-raahat.sh
sudo bash install-raahat.sh
~~~

The script asks for a public hostname/IP and UDP port. It creates `/root/raahat-client.conf` and displays a QR containing the client private key. Treat that QR and config as secrets. Open the chosen UDP port in the VPS security group and review existing firewall rules before using a host with other services.

**This initial server script creates one WireGuard peer only.** It does not install VLESS/REALITY or Shadowsocks, nor does it install a client-side Kill Switch or any of the cross-platform clients.

## Security limitations

- The VPS provider can observe the connecting source IP, timing, traffic volume and server network activity. Application no-log cannot control provider-side metadata.
- DPI resistance is not guaranteed. Traffic analysis, active probing and IP blocking remain possible.
- DNS-over-TLS protects the Unbound-to-upstream hop; the resolver still sees query names.
- Domain-based rules are best-effort and can be bypassed by hard-coded DoH, ECH or direct IPs.
- Zeroization cannot erase copies made by the OS, kernel, swap, crash dumps or hardware.
- The current alpha has no production TUN adapter, native Kill Switch, GUI, DNS client interception, stealth transport sidecar or mobile extension.
- The iOS per-app VPN model differs from Android's consumer app allow/deny list.

Do not use this alpha as a leak-proof production VPN.

## Performance

No speed, latency or CPU figures are claimed yet. The same VPS, client, route, MTU and time window must be used for direct, WireGuard and OpenVPN tests. See [docs/PERFORMANCE.md](docs/PERFORMANCE.md).

## Documents

- [Architecture](docs/ARCHITECTURE.md)
- [Threat Model](docs/THREAT-MODEL.md)
- [Transport and key-exchange matrix](docs/PROTOCOLS.md)
- [Performance test plan](docs/PERFORMANCE.md)
- [Client platform status](clients/README.md)
- [Implementation status](docs/STATUS.md)
