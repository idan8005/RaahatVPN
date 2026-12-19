use base64::{Engine as _, engine::general_purpose::STANDARD};
use boringtun::x25519::{PublicKey, StaticSecret};
use rand_core::OsRng;
use zeroize::{Zeroize, Zeroizing};

use crate::{CoreError, CoreResult};

/// X25519 identity. BoringTun's StaticSecret zeroizes its secret storage on drop.
pub struct KeyPair {
    private: StaticSecret,
    public: PublicKey,
}

impl KeyPair {
    pub fn generate() -> Self {
        let private = StaticSecret::random_from_rng(OsRng);
        let public = PublicKey::from(&private);
        Self { private, public }
    }

    pub fn from_private_key_base64(encoded: &str) -> CoreResult<Self> {
        let mut decoded = STANDARD
            .decode(encoded.trim())
            .map_err(|_| CoreError::InvalidKey)?;
        if decoded.len() != 32 {
            decoded.zeroize();
            return Err(CoreError::InvalidKey);
        }
        let mut raw = [0u8; 32];
        raw.copy_from_slice(&decoded);
        decoded.zeroize();
        let private = StaticSecret::from(raw);
        raw.zeroize();
        let public = PublicKey::from(&private);
        Ok(Self { private, public })
    }

    pub fn public_key(&self) -> [u8; 32] {
        self.public.to_bytes()
    }

    pub fn public_key_base64(&self) -> String {
        STANDARD.encode(self.public.to_bytes())
    }

    /// Exports only on explicit request. Never log or store this in normal app settings.
    pub fn private_key_base64(&self) -> Zeroizing<String> {
        let mut bytes = self.private.to_bytes();
        let encoded = Zeroizing::new(STANDARD.encode(bytes));
        bytes.zeroize();
        encoded
    }

    pub fn into_private(self) -> StaticSecret {
        self.private
    }
}

impl std::fmt::Debug for KeyPair {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("KeyPair")
            .field("public_key", &self.public_key_base64())
            .field("private_key", &"[REDACTED]")
            .finish()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn generated_keys_have_32_byte_public_component() {
        let pair = KeyPair::generate();
        assert_eq!(pair.public_key().len(), 32);
        assert_eq!(STANDARD.decode(pair.public_key_base64()).unwrap().len(), 32);
    }

    #[test]
    fn private_key_round_trip_preserves_public_key() {
        let pair = KeyPair::generate();
        let public = pair.public_key();
        let private = pair.private_key_base64();
        let restored = KeyPair::from_private_key_base64(&private).unwrap();
        assert_eq!(public, restored.public_key());
    }

    #[test]
    fn malformed_private_key_is_rejected() {
        assert!(KeyPair::from_private_key_base64("not-a-key").is_err());
        assert!(KeyPair::from_private_key_base64(&STANDARD.encode([7u8; 31])).is_err());
    }

    #[test]
    fn debug_output_never_contains_private_key() {
        let pair = KeyPair::generate();
        let private = pair.private_key_base64();
        let debug = format!("{pair:?}");
        assert!(debug.contains("[REDACTED]"));
        assert!(!debug.contains(private.as_str()));
    }
}
