# Spec Delta

## Purpose

Define outcome-aware account interaction and the trusted session properties
needed before the shared client can expose authentication.

## ADDED Requirements

### Requirement: Explicit account outcomes
The client SHALL distinguish pending confirmation, rejection, temporary
unavailability, confirmed completion and unknown outcome without inferring
success or delivery from a completed request alone.

#### Scenario: Challenge accepted
- **WHEN** a start operation is accepted for confirmation
- **THEN** the client requests a code without claiming it was delivered or that authentication succeeded.

#### Scenario: Unrecognized outcome
- **WHEN** an outcome is missing, unrecognized or cannot be trusted
- **THEN** the client fails closed and does not present an authenticated state.

### Requirement: Trusted session binding
The account boundary SHALL select and authorize the current session on the
trusted side and SHALL NOT allow client-supplied session identity to select
another session for account commands.

#### Scenario: Foreign session identifier
- **WHEN** a request supplies a session identifier different from its trusted context
- **THEN** the boundary rejects or ignores that identifier and does not act on the foreign session.

### Requirement: Unknown confirmation recovery
After an unknown confirmation outcome the client SHALL prohibit retrying that
confirmation and SHALL require a fresh interactive sign-in with password and
new code after safe handling of the possibly authenticated session.

#### Scenario: Cleanup unresolved
- **WHEN** the server cannot conclusively fence the uncertain attempt and revoke or isolate its possible session
- **THEN** the client remains unauthenticated and recovery remains blocked.

#### Scenario: Delayed confirmation
- **WHEN** the uncertain confirmation completes after recovery is requested
- **THEN** it cannot authenticate the retired session or override the recovered session.

### Requirement: Session lifetime and revocation
The trusted boundary SHALL enforce a sliding 30-day inactivity limit and an
absolute 90-day lifetime and SHALL revoke only the current device session on
ordinary sign-out.

#### Scenario: Expired session
- **WHEN** either lifetime limit is reached
- **THEN** access requiring authentication is denied until a new interactive sign-in.

#### Scenario: Device sign-out
- **WHEN** one device signs out
- **THEN** its session is revoked without signing out other device sessions.

### Requirement: Exposure gate
The account boundary SHALL remain unavailable publicly until its security and
runtime gates are satisfied; native browser-to-app handoff SHALL remain closed
until its mechanism is separately selected and reviewed.

#### Scenario: Unreviewed boundary
- **WHEN** the required security review or safe noninteractive fallback is incomplete
- **THEN** account routes and operations remain closed.
