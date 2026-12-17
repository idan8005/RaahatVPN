use crate::{CoreError, CoreResult};
use serde::{Deserialize, Serialize};
use std::collections::HashMap;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum RouteMode {
    FullTunnel,
    OnlyListed,
    ExcludeListed,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum RouteAction {
    ThroughTunnel,
    OutsideTunnel,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct AppRule {
    pub app_id: String,
    pub action: RouteAction,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct DomainRule {
    pub domain: String,
    pub action: RouteAction,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct RoutingPolicy {
    pub mode: RouteMode,
    #[serde(default)]
    pub apps: Vec<AppRule>,
    #[serde(default)]
    pub domains: Vec<DomainRule>,
    #[serde(default = "default_true")]
    pub route_ipv4: bool,
    #[serde(default = "default_true")]
    pub route_ipv6: bool,
}

fn default_true() -> bool {
    true
}

impl RoutingPolicy {
    pub fn validate(&self) -> CoreResult<()> {
        if self.mode != RouteMode::FullTunnel && self.apps.is_empty() && self.domains.is_empty() {
            return Err(CoreError::InvalidConfig(
                "split-tunnel mode requires an app or domain rule".into(),
            ));
        }
        let mut apps = HashMap::new();
        for rule in &self.apps {
            let id = rule.app_id.trim();
            if id.is_empty() || id.chars().any(|c| matches!(c, '/' | '\\' | '\n' | '\r')) {
                return Err(CoreError::InvalidConfig(
                    "invalid application identifier".into(),
                ));
            }
            if let Some(previous) = apps.insert(id.to_ascii_lowercase(), rule.action) {
                if previous != rule.action {
                    return Err(CoreError::InvalidConfig(
                        "conflicting rules for one application".into(),
                    ));
                }
            }
        }
        let mut domains = HashMap::new();
        for rule in &self.domains {
            let domain = rule.domain.trim().trim_start_matches('.');
            if domain.is_empty()
                || domain.starts_with('-')
                || domain.ends_with('-')
                || !domain.contains('.')
                || !domain
                    .chars()
                    .all(|c| c.is_ascii_alphanumeric() || c == '.' || c == '-')
            {
                return Err(CoreError::InvalidConfig("invalid domain rule".into()));
            }
            let normalized = rule.domain.to_ascii_lowercase();
            if let Some(previous) = domains.insert(normalized, rule.action) {
                if previous != rule.action {
                    return Err(CoreError::InvalidConfig(
                        "conflicting rules for one domain".into(),
                    ));
                }
            }
        }
        Ok(())
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ClientPlatform {
    Windows,
    MacOs,
    Linux,
    Android,
    Ios,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum AppRoutingSupport {
    Native,
    LinuxCgroupOrNetworkNamespace,
    AppleManagedPerAppOnly,
}

pub fn app_routing_support(platform: ClientPlatform) -> AppRoutingSupport {
    match platform {
        ClientPlatform::Windows | ClientPlatform::Android => AppRoutingSupport::Native,
        ClientPlatform::Linux => AppRoutingSupport::LinuxCgroupOrNetworkNamespace,
        ClientPlatform::MacOs | ClientPlatform::Ios => AppRoutingSupport::AppleManagedPerAppOnly,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn full_tunnel_can_have_no_selectors() {
        let policy = RoutingPolicy {
            mode: RouteMode::FullTunnel,
            apps: vec![],
            domains: vec![],
            route_ipv4: true,
            route_ipv6: true,
        };
        assert!(policy.validate().is_ok());
    }

    #[test]
    fn split_tunnel_requires_a_selector() {
        let policy = RoutingPolicy {
            mode: RouteMode::OnlyListed,
            apps: vec![],
            domains: vec![],
            route_ipv4: true,
            route_ipv6: true,
        };
        assert!(policy.validate().is_err());
    }

    #[test]
    fn conflicting_app_rules_are_rejected() {
        let policy = RoutingPolicy {
            mode: RouteMode::OnlyListed,
            apps: vec![
                AppRule {
                    app_id: "firefox".into(),
                    action: RouteAction::ThroughTunnel,
                },
                AppRule {
                    app_id: "Firefox".into(),
                    action: RouteAction::OutsideTunnel,
                },
            ],
            domains: vec![],
            route_ipv4: true,
            route_ipv6: true,
        };
        assert!(policy.validate().is_err());
    }

    #[test]
    fn ios_app_routing_is_marked_as_managed() {
        assert_eq!(
            app_routing_support(ClientPlatform::Ios),
            AppRoutingSupport::AppleManagedPerAppOnly
        );
    }
}
