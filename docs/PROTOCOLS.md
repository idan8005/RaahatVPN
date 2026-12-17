# Transport and key-exchange matrix

| Mode | Packet transport | Key establishment | PQ status | Important caveat |
|---|---|---|---|---|
| WireGuard | UDP | Noise IK with Curve25519; optional symmetric PSK | Not post-quantum | Do not label WireGuard PSK as ML-KEM |
| VLESS + REALITY | TLS-like transport camouflage | Version/handshake dependent; X25519MLKEM768 only when negotiated | Hybrid when negotiated | Not invisible to all DPI or active probing |
| Shadowsocks 2022 | TCP/UDP AEAD proxy | Provisioned pre-shared key | No KEM negotiation | PSK-based; no forward secrecy |

## Rules

- WireGuard interoperability depends on its standard handshake and packet format. Do not silently modify it to add a custom KEM and still call it standard WireGuard.
- WireGuard's optional PSK is a symmetric pre-shared value, not a post-quantum key encapsulation mechanism.
- ML-KEM-768 is a standardized KEM, not simply a renamed Kyber implementation. Use an audited implementation and exact standardized parameters.
- Enable X25519 + ML-KEM-768 only if both exact VLESS/REALITY client and server versions support and negotiate the same hybrid group. Record the negotiated group in a non-secret capability report, not a per-user traffic log.
- Shadowsocks 2022 uses a provisioned PSK. Do not describe it as providing a negotiated ML-KEM exchange or forward secrecy.
- Pin proxy sidecar releases and verify vendor signatures/checksums before packaging.
- Treat fast and stealth transports as independent options. Switching transport must preserve the same DNS, routing, no-log and firewall policy contract.
