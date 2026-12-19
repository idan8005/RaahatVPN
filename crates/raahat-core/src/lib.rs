//! Shared Raahat VPN control and packet-processing primitives.
//! OS TUN devices, firewall enforcement and UI live in platform adapters.

pub mod config;
pub mod identity;
pub mod privacy;
pub mod routing;
pub mod transport;
pub mod wireguard;

use thiserror::Error;

pub type CoreResult<T> = Result<T, CoreError>;

#[derive(Debug, Error)]
pub enum CoreError {
    #[error("invalid configuration: {0}")]
    InvalidConfig(String),
    #[error("invalid key material")]
    InvalidKey,
    #[error("unsupported transport and key-exchange combination")]
    UnsupportedCryptoCombination,
    #[error("WireGuard packet processing failed: {0}")]
    WireGuard(String),
    #[error("configuration parser failed: {0}")]
    Parse(String),
}
