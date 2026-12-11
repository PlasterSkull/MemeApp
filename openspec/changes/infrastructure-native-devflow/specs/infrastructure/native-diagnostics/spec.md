# Spec Delta

## Purpose

Provide a controlled development diagnostics capability for the native host without exposing its diagnostic interfaces in production releases.

## ADDED Requirements

### Requirement: Development-only native diagnostics
The native host SHALL include and activate optional diagnostic agent and Hybrid inspection components only in Debug builds.

#### Scenario: Release build
- **WHEN** the native host is built in Release
- **THEN** its dependency graph and output exclude the development diagnostic agent and diagnostic CDP bridge.

#### Scenario: Debug build
- **WHEN** a developer builds the native host in Debug with the documented development tooling enabled
- **THEN** supported diagnostic capabilities are available only in the documented trusted local environment.

### Requirement: Diagnostic safety
Development diagnostics SHALL NOT require disabling TLS or changing access controls and SHALL NOT expose interfaces to untrusted networks.

#### Scenario: Unsafe or unknown binding
- **WHEN** the diagnostic listener's exposure cannot be established as safe for the intended environment
- **THEN** the developer does not start it and records the limitation.

### Requirement: Reproducible diagnostic guidance
The project SHALL document versions, installation, security limitations, practical verification, and the difference between verified and unverified platforms.

#### Scenario: Platform cannot be tested
- **WHEN** a platform or feature cannot be exercised safely
- **THEN** the guidance identifies it as unverified rather than claiming support.
