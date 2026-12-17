use crate::{CoreError, CoreResult};
use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum TransportMode {
    WireGuard,
    VlessReality,
    Shadowsocks2022,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum KeyExchange {
    X25519,
    X25519MlKem768,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct TransportProfile {
    pub mode: TransportMode,
    pub key_exchange: KeyExchange,
}

impl TransportProfile {
    pub fn validate(&self) -> CoreResult<()> {
        match (self.mode, self.key_exchange) {
            (TransportMode::WireGuard, KeyExchange::X25519) => Ok(()),
            (TransportMode::VlessReality, _) => Ok(()),
            (TransportMode::Shadowsocks2022, KeyExchange::X25519) => Ok(()),
            _ => Err(CoreError::UnsupportedCryptoCombination),
        }
    }

    pub fn is_post_quantum_hybrid(&self) -> bool {
        self.mode == TransportMode::VlessReality && self.key_exchange == KeyExchange::X25519MlKem768
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn wireguard_is_not_mislabelled_as_post_quantum() {
        let profile = TransportProfile {
            mode: TransportMode::WireGuard,
            key_exchange: KeyExchange::X25519MlKem768,
        };
        assert!(profile.validate().is_err());
        assert!(
            !TransportProfile {
                mode: TransportMode::WireGuard,
                key_exchange: KeyExchange::X25519
            }
            .is_post_quantum_hybrid()
        );
    }

    #[test]
    fn vless_can_select_hybrid_exchange() {
        let profile = TransportProfile {
            mode: TransportMode::VlessReality,
            key_exchange: KeyExchange::X25519MlKem768,
        };
        assert!(profile.validate().is_ok());
        assert!(profile.is_post_quantum_hybrid());
    }

    #[test]
    fn shadowsocks_does_not_claim_ml_kem() {
        let profile = TransportProfile {
            mode: TransportMode::Shadowsocks2022,
            key_exchange: KeyExchange::X25519MlKem768,
        };
        assert!(profile.validate().is_err());
    }
}
