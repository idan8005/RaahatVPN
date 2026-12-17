use std::{collections::HashSet, net::IpAddr};

use base64::{Engine as _, engine::general_purpose::STANDARD};
use ipnet::IpNet;
use serde::{Deserialize, Serialize};

use crate::{CoreError, CoreResult};

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ServerConfig {
    pub public_endpoint: String,
    pub listen_port: u16,
    pub interface_address: IpNet,
    pub dns_address: IpAddr,
    #[serde(default = "default_mtu")]
    pub mtu: u16,
    #[serde(default)]
    pub peers: Vec<PeerConfig>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct PeerConfig {
    pub name: String,
    pub public_key: String,
    pub assigned_address: IpNet,
    #[serde(default)]
    pub allowed_ips: Vec<IpNet>,
}

fn default_mtu() -> u16 {
    1380
}

impl ServerConfig {
    pub fn parse_toml(input: &str) -> CoreResult<Self> {
        let parsed: Self = toml::from_str(input).map_err(|e| CoreError::Parse(e.to_string()))?;
        parsed.validate()?;
        Ok(parsed)
    }

    pub fn validate(&self) -> CoreResult<()> {
        if self.listen_port == 0 {
            return Err(CoreError::InvalidConfig(
                "listen_port must be between 1 and 65535".into(),
            ));
        }
        if !(1280..=1500).contains(&self.mtu) {
            return Err(CoreError::InvalidConfig(
                "MTU must be between 1280 and 1500".into(),
            ));
        }
        validate_endpoint(&self.public_endpoint)?;

        let mut public_keys = HashSet::new();
        let mut assigned = HashSet::new();
        for peer in &self.peers {
            if peer.name.trim().is_empty() {
                return Err(CoreError::InvalidConfig("peer name cannot be empty".into()));
            }
            let key = STANDARD.decode(peer.public_key.trim()).map_err(|_| {
                CoreError::InvalidConfig("peer public key is not valid base64".into())
            })?;
            if key.len() != 32 || key.iter().all(|byte| *byte == 0) {
                return Err(CoreError::InvalidConfig(
                    "peer public key must be a non-zero 32-byte key".into(),
                ));
            }
            if !public_keys.insert(peer.public_key.clone()) {
                return Err(CoreError::InvalidConfig("duplicate peer public key".into()));
            }
            if !assigned.insert(peer.assigned_address) {
                return Err(CoreError::InvalidConfig("duplicate peer address".into()));
            }
            for network in &peer.allowed_ips {
                let is_default_route = match network {
                    IpNet::V4(value) => value.prefix_len() == 0,
                    IpNet::V6(value) => value.prefix_len() == 0,
                };
                if is_default_route {
                    return Err(CoreError::InvalidConfig(
                        "server-side peer must not claim a default route".into(),
                    ));
                }
            }
        }
        Ok(())
    }
}

fn validate_endpoint(endpoint: &str) -> CoreResult<()> {
    let endpoint = endpoint.trim();
    if endpoint.is_empty() || endpoint.chars().any(char::is_whitespace) {
        return Err(CoreError::InvalidConfig(
            "public_endpoint is empty or contains whitespace".into(),
        ));
    }
    let (_, port) = endpoint
        .rsplit_once(':')
        .ok_or_else(|| CoreError::InvalidConfig("public_endpoint must include a port".into()))?;
    let port: u16 = port
        .parse()
        .map_err(|_| CoreError::InvalidConfig("public_endpoint port is invalid".into()))?;
    if port == 0 {
        return Err(CoreError::InvalidConfig(
            "public_endpoint port cannot be zero".into(),
        ));
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn valid_config() -> ServerConfig {
        ServerConfig {
            public_endpoint: "vpn.example.net:51820".into(),
            listen_port: 51820,
            interface_address: "10.77.0.1/24".parse().unwrap(),
            dns_address: "10.77.0.1".parse().unwrap(),
            mtu: 1380,
            peers: vec![PeerConfig {
                name: "test-peer".into(),
                public_key: STANDARD.encode([9u8; 32]),
                assigned_address: "10.77.0.2/32".parse().unwrap(),
                allowed_ips: vec!["10.77.0.2/32".parse().unwrap()],
            }],
        }
    }

    #[test]
    fn valid_configuration_passes() {
        assert!(valid_config().validate().is_ok());
    }

    #[test]
    fn invalid_port_is_rejected() {
        let mut config = valid_config();
        config.listen_port = 0;
        assert!(config.validate().is_err());
    }

    #[test]
    fn duplicate_peer_address_is_rejected() {
        let mut config = valid_config();
        let mut second = config.peers[0].clone();
        second.name = "another".into();
        second.public_key = STANDARD.encode([10u8; 32]);
        config.peers.push(second);
        assert!(config.validate().is_err());
    }

    #[test]
    fn peer_cannot_claim_default_route() {
        let mut config = valid_config();
        config.peers[0].allowed_ips = vec!["0.0.0.0/0".parse().unwrap()];
        assert!(config.validate().is_err());
    }
}
