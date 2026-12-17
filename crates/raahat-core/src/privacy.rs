use crate::{CoreError, CoreResult};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct PrivacyPolicy {
    pub traffic_logs: bool,
    pub dns_query_logs: bool,
    pub public_endpoint_logs: bool,
    pub payload_logs: bool,
    pub telemetry: bool,
}

impl Default for PrivacyPolicy {
    fn default() -> Self {
        Self {
            traffic_logs: false,
            dns_query_logs: false,
            public_endpoint_logs: false,
            payload_logs: false,
            telemetry: false,
        }
    }
}

impl PrivacyPolicy {
    pub fn validate(&self) -> CoreResult<()> {
        if self.traffic_logs
            || self.dns_query_logs
            || self.public_endpoint_logs
            || self.payload_logs
            || self.telemetry
        {
            return Err(CoreError::InvalidConfig(
                "this build enforces no traffic logs and no telemetry".into(),
            ));
        }
        Ok(())
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum DiagnosticCode {
    Startup,
    TunnelStateChanged,
    ConfigurationRejected,
    PlatformAdapterUnavailable,
}

impl DiagnosticCode {
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Startup => "startup",
            Self::TunnelStateChanged => "tunnel_state_changed",
            Self::ConfigurationRejected => "configuration_rejected",
            Self::PlatformAdapterUnavailable => "platform_adapter_unavailable",
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn default_policy_is_strict() {
        assert!(PrivacyPolicy::default().validate().is_ok());
    }

    #[test]
    fn traffic_logging_cannot_be_enabled() {
        let policy = PrivacyPolicy {
            traffic_logs: true,
            ..PrivacyPolicy::default()
        };
        assert!(policy.validate().is_err());
    }

    #[test]
    fn diagnostic_labels_are_static() {
        assert_eq!(DiagnosticCode::Startup.as_str(), "startup");
    }
}
