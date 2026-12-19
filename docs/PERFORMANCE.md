# Performance plan: Raahat VPN vs OpenVPN

No performance numbers are claimed for alpha.1. The current code is not yet a functioning cross-platform packet tunnel, so a comparison would be premature.

## Test matrix

1. Direct internet baseline.
2. WireGuard (BoringTun userspace client, Linux kernel WireGuard server).
3. OpenVPN UDP with the same endpoint, MTU and route.
4. OpenVPN DCO, when supported, recorded as a separate configuration.
5. VLESS + REALITY and Shadowsocks 2022 after their adapters are implemented.

## Fair-test controls

- Same VPS instance, CPU class, region, public IP, firewall, test client, access network and measurement window.
- Same tunnel MTU, route scope, DNS resolver and test destination.
- Repeat each test at least three times; avoid comparing congested Wi-Fi to quiet Ethernet.
- Report median and p95, not only the best result.
- Record protocol, implementation version, kernel, CPU, MTU, concurrency and timestamp.

## Measurements

- RTT: 100 application-level or ICMP probes to a stable endpoint; report median, p95 and packet loss.
- TCP throughput: three 60-second iperf3 tests in both directions, with one stream and four parallel streams.
- UDP: several offered rates; report delivered throughput, loss and jitter.
- CPU: client and server process/kernel CPU during idle and sustained transfer; report average and p95.
- Memory: resident memory after five minutes idle and under sustained transfer.
- Reconnect: time from forced packet loss to restored application traffic.
- DNS: query resolution time and successful resolution during reconnect.
- Leak tests: external IPv4, IPv6 and resolver identity before, during, and immediately after disconnect.

## Example commands

Server:

~~~bash
iperf3 -s
~~~

Client:

~~~bash
ping -c 100 SERVER_TUNNEL_IP
iperf3 -c SERVER_TUNNEL_IP -t 60 -P 1
iperf3 -c SERVER_TUNNEL_IP -t 60 -P 4
iperf3 -c SERVER_TUNNEL_IP -t 60 -P 4 -R
pidstat -p ALL 1 60
~~~

## Interpreting results

WireGuard commonly has a lower-overhead packet path than user-space TLS/proxy transports, but actual performance depends on CPU, access network, route, MTU, server location and congestion. OpenVPN DCO can materially alter OpenVPN CPU costs and must not be omitted from a fair comparison.

BBR is a TCP congestion-control algorithm. Setting it on a VPN gateway does not automatically accelerate arbitrary forwarded TCP sessions; congestion control normally runs at the TCP endpoints. Report the exact host where BBR is active.
