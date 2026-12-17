# Build status — v2-rust-core

- Branch: v2-rust-core
- Version: 1.0.0-alpha.1
- Rust core: configuration validation, identity management, routing and transport-policy checks, privacy defaults, and the BoringTun userspace packet wrapper are present.
- Latest CI run: 50167901620 on commit 14aa5f592803d378508a9bb43605e9435289e871.
- Latest confirmed Linux checks: rustfmt, cargo test (18 tests), Clippy with warnings denied, and bash syntax check all passed.
- Windows and macOS matrix jobs were still running/queued at the time this status file was updated; use the Actions run link for the final state.
- Server: first Ubuntu/Debian WireGuard-only bootstrap script is present; it creates one initial peer and starts Unbound after wg0 has its internal address.
- Client: OS TUN adapters, client-side Kill Switches, GUI, VLESS/REALITY sidecar and Shadowsocks sidecar are not implemented in this alpha.
- DNS: server-side Unbound DNS-over-TLS configuration is included; client DNS interception/leak tests are not yet implemented.
- Performance: no measured throughput, latency or CPU comparison numbers are claimed yet.
- Do not use this alpha as a production or leak-proof VPN.
