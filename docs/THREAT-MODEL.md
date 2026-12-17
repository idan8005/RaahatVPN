# Threat Model

## Protected assets

- Client X25519 private key and optional WireGuard PSK.
- Plaintext user packets before encryption and after authenticated decryption.
- DNS requests and route-selection policy.
- Server key material, peer assignment and firewall state.
- Integrity of updates and transport configuration.

## Adversaries and trust boundaries

1. Local network, ISP, Wi-Fi operator and DPI middlebox.
2. Active scanner or censor able to probe endpoints, block IPs/ports or correlate flows.
3. VPS provider, cloud control plane, host administrator and upstream network.
4. Malicious or compromised VPN server.
5. Compromised client device, kernel, browser or destination service.
6. DNS resolver operator.

## Intended protections

- WireGuard authenticates peers and provides packet confidentiality/integrity according to its specified cipher suite.
- The application defaults to no traffic logs, no DNS-query logs, no endpoint logs and no telemetry.
- In-memory key objects use zeroizing types where supported; Unix key files use restrictive permissions.
- The initial server resolver is Unbound listening on the VPN-side address and forwarding upstream over TLS.
- The initial client profile sends IPv4 and IPv6 default routes through the tunnel. The initial server does not forward public IPv6, so IPv6 internet access is intentionally unavailable rather than silently sent outside the tunnel.
- The route-policy model rejects contradictory app rules and unsafe empty split-tunnel policies.

## What is not protected

- **The VPS operator can see metadata.** The provider and host can usually observe the client's public source IP, connection timing, packet sizes, volumes and server network destinations. Application no-log cannot control provider, hypervisor, kernel or upstream records.
- **The VPN server is trusted.** It can see user traffic after tunnel decryption. HTTPS remains necessary for application-layer confidentiality.
- **DPI resistance is not guaranteed.** Traffic analysis, timing/size correlation, active probing, fingerprinting, IP/port blocking and global correlation remain possible. REALITY and Shadowsocks do not promise undetectability.
- **DNS-over-TLS does not hide DNS from the resolver.** The resolver operator still sees queried names; DoT protects the hop between Unbound and the upstream resolver.
- **Domain policies can be bypassed.** Hard-coded DoH, embedded DNS, ECH, direct IPs, QUIC and non-system resolvers can defeat domain-to-route classification.
- **Endpoint compromise is out of scope.** Malware, admin/root access, keyloggers, OS/kernel exploits and malicious firmware can read plaintext or secret keys.
- **Zeroization has limits.** It cannot erase copies made by the compiler, OS, kernel, swap, hibernation image, crash dump, backups, hardware or another process.
- **No logs does not mean no metadata anywhere.** OSes, hosting providers, DNS resolvers and destination services have independent retention policies.

## Key lifecycle rules

- Generate keys using a cryptographically secure OS RNG.
- Never put private keys in normal settings, logs, telemetry, crash reports, issue trackers or Git.
- Store secrets in platform secure storage where available; on Unix use restrictive file permissions.
- Export a private key only for an explicit pairing/QR operation and warn that QR images contain the full secret.
- Use zeroizing types for secret buffers where supported by the selected crypto library.
- Rotate or revoke a peer by replacing its public-key authorization on the server; deleting a local config alone is not revocation.

## Required pre-release security tests

- IPv4 and IPv6 external address checks before, during and after tunnel loss.
- DNS leak checks against known resolvers, including DoT/DoH bypass scenarios.
- Packet capture during connect, reconnect, sleep/resume, interface switch and crash.
- Kill Switch tests with forced process termination, driver failure and blocked server endpoint.
- Secret scanning of release artifacts and repository history.
- Review of every logging path and third-party dependency.
- Independent code and installer review before production use.

The current alpha has no client TUN adapter or client-side Kill Switch. It is not a leak-proof production VPN.
