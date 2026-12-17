#!/usr/bin/env bash
set -Eeuo pipefail
umask 077

log() { printf '[Raahat VPN] %s\n' "$1"; }
die() { printf '[Raahat VPN] ERROR: %s\n' "$1" >&2; exit 1; }

[[ "$(id -u)" -eq 0 ]] || die "Run as root: sudo bash install-server.sh"
[[ -r /etc/os-release ]] || die "Cannot identify Linux distribution."
. /etc/os-release
case "${ID:-}" in ubuntu|debian) ;; *) die "Only Ubuntu and Debian are supported: ${ID:-unknown}" ;; esac
command -v systemctl >/dev/null 2>&1 || die "systemd is required."
command -v ip >/dev/null 2>&1 || die "iproute2 is required."
if systemctl is-active --quiet firewalld 2>/dev/null; then die "firewalld is active; refusing to modify an unsupported firewall."; fi

read -r -p "Public hostname or IP (without port): " SERVER_HOST
[[ -n "$SERVER_HOST" && "$SERVER_HOST" != *[[:space:]]* && "$SERVER_HOST" != */* ]] || die "Invalid endpoint."
read -r -p "WireGuard UDP port [51820]: " WG_PORT
WG_PORT="${WG_PORT:-51820}"
[[ "$WG_PORT" =~ ^[0-9]+$ ]] && (( WG_PORT >= 1 && WG_PORT <= 65535 )) || die "Invalid UDP port."
WAN_IF="$(ip -4 route show default | awk 'NR==1 {print $5}')"
[[ -n "$WAN_IF" ]] || die "Cannot detect public interface."

apt-get update
DEBIAN_FRONTEND=noninteractive apt-get install -y wireguard-tools nftables unbound qrencode iproute2

BASE=/etc/raahat-vpn
KEYS="$BASE/keys"
mkdir -p "$KEYS" /etc/nftables.d
chmod 700 "$BASE" "$KEYS"
[[ ! -e /etc/wireguard/wg0.conf ]] || die "wg0.conf exists; back it up before installing."
[[ ! -e "$KEYS/server-private.key" ]] || die "Existing Raahat keys found; refusing to overwrite."

wg genkey > "$KEYS/server-private.key"
wg pubkey < "$KEYS/server-private.key" > "$KEYS/server-public.key"
wg genkey > "$KEYS/client-private.key"
wg pubkey < "$KEYS/client-private.key" > "$KEYS/client-public.key"
chmod 600 "$KEYS"/*private.key
chmod 644 "$KEYS"/*public.key

SERVER_PRIVATE="$(cat "$KEYS/server-private.key")"
CLIENT_PRIVATE="$(cat "$KEYS/client-private.key")"
CLIENT_PUBLIC="$(cat "$KEYS/client-public.key")"
cat > /etc/wireguard/wg0.conf <<EOF
[Interface]
Address = 10.77.0.1/24, fd77:77:77::1/64
ListenPort = $WG_PORT
PrivateKey = $SERVER_PRIVATE
MTU = 1380
SaveConfig = false

[Peer]
PublicKey = $CLIENT_PUBLIC
AllowedIPs = 10.77.0.2/32, fd77:77:77::2/128
EOF
chmod 600 /etc/wireguard/wg0.conf
unset SERVER_PRIVATE CLIENT_PRIVATE CLIENT_PUBLIC

cat > /etc/unbound/unbound.conf.d/raahat-vpn.conf <<'EOF'
server:
  interface: 10.77.0.1
  access-control: 10.77.0.0/24 allow
  do-ip4: yes
  do-ip6: no
  do-udp: yes
  do-tcp: yes
  hide-identity: yes
  hide-version: yes
  qname-minimisation: yes
  use-syslog: no
  logfile: ""
  verbosity: 0
forward-zone:
  name: "."
  forward-tls-upstream: yes
  forward-addr: 1.1.1.1@853#cloudflare-dns.com
  forward-addr: 9.9.9.9@853#dns.quad9.net
EOF
unbound-checkconf

cat > /etc/sysctl.d/90-raahat-vpn.conf <<'EOF'
net.ipv4.ip_forward = 1
net.ipv6.conf.all.forwarding = 1
net.core.default_qdisc = fq
EOF
modprobe tcp_bbr 2>/dev/null || true
if grep -qw bbr /proc/sys/net/ipv4/tcp_available_congestion_control 2>/dev/null; then
  printf 'net.ipv4.tcp_congestion_control = bbr\n' >> /etc/sysctl.d/90-raahat-vpn.conf
  log "BBR enabled for TCP flows where supported."
else
  log "BBR unavailable on this kernel; continuing without it."
fi
sysctl --system >/dev/null

cat > /etc/nftables.d/raahat-vpn.nft <<EOF
table inet raahat_vpn {
  chain input {
    type filter hook input priority -10; policy accept;
    udp dport $WG_PORT accept
  }
  chain forward {
    type filter hook forward priority -10; policy accept;
    iifname "wg0" oifname "$WAN_IF" ip saddr 10.77.0.0/24 accept
    iifname "$WAN_IF" oifname "wg0" ct state established,related accept
    iifname "wg0" oifname "$WAN_IF" ip6 drop
  }
  chain postrouting {
    type nat hook postrouting priority srcnat; policy accept;
    oifname "$WAN_IF" ip saddr 10.77.0.0/24 masquerade
  }
}
EOF
touch /etc/nftables.conf
if ! grep -Fq 'include "/etc/nftables.d/*.nft"' /etc/nftables.conf; then
  printf '\ninclude "/etc/nftables.d/*.nft"\n' >> /etc/nftables.conf
fi
nft delete table inet raahat_vpn 2>/dev/null || true
nft -c -f /etc/nftables.d/raahat-vpn.nft
nft -f /etc/nftables.d/raahat-vpn.nft
systemctl enable nftables >/dev/null 2>&1 || true

if command -v ufw >/dev/null 2>&1 && ufw status 2>/dev/null | grep -q "Status: active"; then
  ufw allow "$WG_PORT/udp"
  ufw route allow in on wg0 out on "$WAN_IF"
  log "UFW UDP and forwarding rules added."
else
  log "Review any pre-existing default-drop firewall chains and your VPS security-group rules."
fi

CLIENT_CONF=/root/raahat-client.conf
cat > "$CLIENT_CONF" <<EOF
[Interface]
PrivateKey = $(cat "$KEYS/client-private.key")
Address = 10.77.0.2/32, fd77:77:77::2/128
DNS = 10.77.0.1
MTU = 1380

[Peer]
PublicKey = $(cat "$KEYS/server-public.key")
Endpoint = $SERVER_HOST:$WG_PORT
AllowedIPs = 0.0.0.0/0, ::/0
PersistentKeepalive = 25
EOF
chmod 600 "$CLIENT_CONF"

systemctl enable --now wg-quick@wg0
ip -4 addr show dev wg0 | grep -q "10.77.0.1/24" || die "WireGuard interface address did not appear."
systemctl enable --now unbound
systemctl restart unbound
systemctl status --no-pager wg-quick@wg0 >/dev/null
log "WireGuard server configured. Client config: $CLIENT_CONF"
log "QR below contains a private key. Do not share or photograph it."
qrencode -t ansiutf8 < "$CLIENT_CONF"
log "IPv6 is routed into the tunnel but is not forwarded to public IPv6 in this initial profile."
log "This server script does not install cross-platform clients or a client-side Kill Switch."
