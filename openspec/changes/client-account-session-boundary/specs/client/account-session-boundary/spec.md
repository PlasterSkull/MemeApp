# Spec Delta

## Purpose

Define outcome-aware account interaction and the trusted session properties
needed before the shared client can expose authentication.

## ADDED Requirements

### Requirement: Explicit local development confirmation code
The explicitly enabled isolated local account composition SHALL use one
preconfigured development confirmation code, while ordinary and production
compositions SHALL use random confirmation codes. The fixed code SHALL NOT
be treated as a production security control.

#### Scenario: Explicit local development mode
- **WHEN** the local account composition is explicitly enabled in Development with a valid configured code
- **THEN** it uses that configured code for its confirmation issuances.

#### Scenario: Ordinary or production composition
- **WHEN** the local account composition is not enabled
- **THEN** the Users module uses its random confirmation-code generator.

#### Scenario: Local mode selected with production environment
- **WHEN** local account mode is selected but the process environment is not explicitly Development
- **THEN** the local composition refuses to start.

### Requirement: Explicit account outcomes
The client SHALL distinguish pending confirmation, rejection, temporary
unavailability, confirmed completion and unknown outcome without inferring
success or delivery from a completed request alone.

#### Scenario: Challenge accepted
- **WHEN** a start operation is accepted for confirmation
- **THEN** the client requests a code without claiming it was delivered or that authentication succeeded.

#### Scenario: Registration confirmation succeeds
- **WHEN** registration confirmation succeeds and the current session is authenticated
- **THEN** the user is signed in without another password or confirmation code, and the session is retained according to the session policy.

#### Scenario: Current session is already signed in
- **WHEN** the current session is positively observed as authenticated
- **THEN** the client presents the current signed-in state or enters the application rather than reporting an unknown outcome.

#### Scenario: Unrecognized outcome
- **WHEN** an outcome is missing, unrecognized or cannot be trusted
- **THEN** the client fails closed and does not present an authenticated state.

#### Scenario: Issuance reply is lost
- **WHEN** the response to a code issuance is lost or delivery is indeterminate
- **THEN** the client does not claim delivery or blindly issue a replacement, and the original attempt is reconciled if possible or remains blocked.

#### Scenario: Delivery cannot be reconciled
- **WHEN** the outcome of dispatch cannot be determined
- **THEN** the attempt remains unresolved and a new issuance is blocked until idempotent retirement is established.

#### Scenario: Challenge replaced elsewhere
- **WHEN** another accepted issuance replaces a pending challenge
- **THEN** the replaced challenge cannot authenticate and the client receives no disclosure of another device's activity.

#### Scenario: Definite code rejection
- **WHEN** a confirmation code is rejected and the trusted operation establishes that its failed attempt was recorded with attempts remaining at that update
- **THEN** the client presents a rejection and can accept another code without claiming authentication.

#### Scenario: Final code attempt
- **WHEN** a confirmation code is rejected and its recorded decrement consumes the final attempt
- **THEN** the client stops offering confirmation for that attempt and explains that a new sign-in and code are needed.

#### Scenario: Indeterminate confirmation failure
- **WHEN** a confirmation failure cannot be distinguished from an unknown outcome
- **THEN** the client does not present it as a definite code rejection.

### Requirement: Trusted session binding
The account boundary SHALL select and authorize the current session on the
trusted side and SHALL NOT allow client-supplied session identity to select
another session for account commands.

#### Scenario: Foreign session identifier
- **WHEN** a request supplies a session identifier different from its trusted context
- **THEN** the boundary rejects or ignores that identifier and does not act on the foreign session.

#### Scenario: Reconnect or validator failure
- **WHEN** a protected operation follows reconnect, revocation, expired authority, validator failure or replacement with a fresh session
- **THEN** the operation requires a new authoritative check and cannot inherit the prior session's authorization.

### Requirement: Unknown confirmation recovery
After an unknown confirmation outcome the client SHALL prohibit retrying that
confirmation and SHALL require a fresh interactive sign-in with password and
new code after safe handling of the possibly authenticated session.

#### Scenario: Cleanup unresolved
- **WHEN** the server cannot conclusively fence the uncertain attempt and revoke or isolate its possible session
- **THEN** the client remains unauthenticated and recovery remains blocked.

#### Scenario: Delayed confirmation
- **WHEN** an uncertain confirmation attempts to commit after retirement takes effect
- **THEN** it cannot authenticate the retired session or override the recovered session.

#### Scenario: Confirmation wins the race
- **WHEN** confirmation commits before retirement takes effect
- **THEN** recovery revokes or isolates that exact session generation before allowing a fresh sign-in.

#### Scenario: Recovery reply is lost
- **WHEN** recovery commits but its response is lost or the host crashes
- **THEN** repeating or reconciling recovery uses durable attempt state and cannot create an additional authenticated session.

#### Scenario: Previous binding is unavailable
- **WHEN** a new cookie or circuit cannot be securely associated with the uncertain prior generation
- **THEN** recovery remains blocked and no client-supplied selector is accepted as proof.

### Requirement: Session lifetime and revocation
The trusted boundary SHALL enforce a sliding 30-day inactivity limit and an
absolute 90-day lifetime and SHALL revoke only the current device session on
ordinary sign-out.

#### Scenario: Expired session
- **WHEN** a protected operation reaches its authorization point at or after either lifetime limit
- **THEN** it is denied until a new interactive sign-in.

#### Scenario: Deadline crosses during a transaction
- **WHEN** a protected mutation is authorized before its deadline but might commit after it
- **THEN** the admitted transaction may commit after the deadline, while a new operation at or after the deadline is denied.

#### Scenario: New authenticated generation
- **WHEN** the first authentication for a new generation commits
- **THEN** its absolute origin and initial activity are the same trusted time from the final locked check before that commit.

#### Scenario: Failed or uncertain activity
- **WHEN** a qualifying operation fails or its commit outcome is unknown
- **THEN** failure does not extend activity and an unknown commit is reconciled from durable state rather than assumed successful.

#### Scenario: Invalid clock
- **WHEN** trusted time is unavailable, indeterminate or regresses
- **THEN** protected work is denied.

#### Scenario: Device sign-out
- **WHEN** one device signs out
- **THEN** its session is revoked without signing out other device sessions.

#### Scenario: Operation races revocation
- **WHEN** revocation or expiry takes effect before a protected mutation's authorization point
- **THEN** that mutation cannot commit under the revoked or expired session.

#### Scenario: Renewal or authority is uncertain
- **WHEN** the trusted authority is unavailable or session status is indeterminate
- **THEN** protected work is denied and renewal cannot revive that session.

### Requirement: Sensitive data handling
The account system SHALL protect session credentials, passwords and codes
throughout command serialization, storage, logs, traces and retained exports.

#### Scenario: Diagnostic capture
- **WHEN** account commands or failures are recorded or exported
- **THEN** sensitive values are not exposed and approved access and retention limits apply.

### Requirement: Exposure gate
The account boundary SHALL remain unavailable publicly until its security and
runtime gates are satisfied; native browser-to-app handoff SHALL remain closed
until its mechanism is separately selected and reviewed.

#### Scenario: Unreviewed boundary
- **WHEN** the required security review or safe noninteractive fallback is incomplete
- **THEN** account routes and operations remain closed.
