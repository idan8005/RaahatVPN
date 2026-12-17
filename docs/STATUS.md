# Build status — v2-rust-core

- Branch: v2-rust-core
- Version: 1.0.0-alpha.1
- Rust core: configuration validation, identity management, routing and transport-policy checks, privacy defaults, and BoringTun packet wrapper are present.
- Unit tests: macOS runner passed `cargo test --workspace` in CI run 50167006772; cross-platform CI is being rerun after a formatting-workflow race.
- Server: first Ubuntu/Debian WireGuard-only bootstrap script is present; it is not the stealth transport installer.
- Client: TUN adapters, platform Kill Switches, GUI, VLESS/REALITY sidecar and Shadowsocks sidecar are not implemented in this alpha.
- Performance: no measured comparison numbers are claimed yet.
- Do not use this alpha as a production leak-proof VPN.
