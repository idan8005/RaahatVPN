use crate::{CoreError, CoreResult};
use boringtun::{
    noise::{Tunn, TunnResult},
    x25519::{PublicKey, StaticSecret},
};
use std::net::IpAddr;

/// Owns one userspace WireGuard peer session. The platform must provide TUN and UDP I/O.
pub struct WireGuardSession {
    tunnel: Tunn,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum PacketOutcome {
    Network(Vec<u8>),
    Tunnel(Vec<u8>),
    Done,
}

impl WireGuardSession {
    pub fn new(
        local_private_key: StaticSecret,
        peer_public_key: [u8; 32],
        preshared_key: Option<[u8; 32]>,
        peer_index: u32,
    ) -> Self {
        let tunnel = Tunn::new(
            local_private_key,
            PublicKey::from(peer_public_key),
            preshared_key,
            Some(25),
            peer_index,
            None,
        );
        Self { tunnel }
    }

    pub fn encapsulate(&mut self, ip_packet: &[u8]) -> CoreResult<PacketOutcome> {
        let mut output = vec![0u8; ip_packet.len().saturating_add(256).max(148)];
        match self.tunnel.encapsulate(ip_packet, &mut output) {
            TunnResult::WriteToNetwork(packet) => Ok(PacketOutcome::Network(packet.to_vec())),
            TunnResult::Done => Ok(PacketOutcome::Done),
            TunnResult::Err(error) => Err(CoreError::WireGuard(format!("{error:?}"))),
            _ => Err(CoreError::WireGuard(
                "unexpected encapsulation result".into(),
            )),
        }
    }

    pub fn decapsulate(
        &mut self,
        source: Option<IpAddr>,
        datagram: &[u8],
    ) -> CoreResult<PacketOutcome> {
        let mut output = vec![0u8; 65_535];
        match self.tunnel.decapsulate(source, datagram, &mut output) {
            TunnResult::WriteToNetwork(packet) => Ok(PacketOutcome::Network(packet.to_vec())),
            TunnResult::WriteToTunnelV4(packet, _) | TunnResult::WriteToTunnelV6(packet, _) => {
                Ok(PacketOutcome::Tunnel(packet.to_vec()))
            }
            TunnResult::Done => Ok(PacketOutcome::Done),
            TunnResult::Err(error) => Err(CoreError::WireGuard(format!("{error:?}"))),
        }
    }

    pub fn update_timers(&mut self) -> CoreResult<PacketOutcome> {
        let mut output = vec![0u8; 256];
        match self.tunnel.update_timers(&mut output) {
            TunnResult::WriteToNetwork(packet) => Ok(PacketOutcome::Network(packet.to_vec())),
            TunnResult::Done => Ok(PacketOutcome::Done),
            TunnResult::Err(error) => Err(CoreError::WireGuard(format!("{error:?}"))),
            _ => Err(CoreError::WireGuard("unexpected timer result".into())),
        }
    }
}
