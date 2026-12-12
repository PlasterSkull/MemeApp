# server/account-sign-in Specification

## Purpose

Define local Users registration and sign-in behavior without introducing public account endpoints or claiming mail delivery.

## Requirements

### Requirement: Register an unconfirmed account
Users SHALL validate login, email and password, enforce unique normalized identifiers and store a password hash. Availability reads SHALL NOT reserve identifiers.

#### Scenario: Available identifiers
- **WHEN** registration accepts valid new details
- **THEN** it creates an unconfirmed account and requests confirmation without authenticating the session.

#### Scenario: Identifier is taken
- **WHEN** either normalized identifier already belongs to an account
- **THEN** registration reports login or email unavailable without replacing the account.

### Requirement: Password-bound interactive sign-in
Users SHALL accept login or email plus password and require a purpose-specific code before authenticating the trusted session.

#### Scenario: Unconfirmed account
- **WHEN** the password is correct and a fresh issuance is accepted for an unconfirmed account
- **THEN** the result directs the caller to confirm registration; confirmation marks the email verified and signs in without a second challenge.

#### Scenario: Confirmed account
- **WHEN** the password is correct and a fresh issuance is accepted for a confirmed account
- **THEN** only sign-in confirmation in the same session can complete this attempt.

#### Scenario: Invalid credentials
- **WHEN** the identifier is unknown or the password is incorrect
- **THEN** sign-in reports invalid credentials and does not issue a code.

### Requirement: Bounded single-use confirmation
Users SHALL bind each four-digit code to a specific issuance, user, session and purpose, with at most ten minutes of validity and five guesses. Successful consumption SHALL authorize at most one matching session sign-in.

#### Scenario: Replaced, expired or exhausted issuance
- **WHEN** confirmation is submitted against an issuance that is no longer active
- **THEN** the handler rejects it, even if a verifier still exists in the cache.

#### Scenario: Concurrent confirmation
- **WHEN** two matching submissions race
- **THEN** at most one consumes the issuance and commits sign-in.

#### Scenario: Wrong purpose or session
- **WHEN** the submitted code has no matching active issuance for this session and handler
- **THEN** the handler does not authenticate the session.

### Requirement: Local-only delivery boundary
The MVP SHALL keep account commands internal and SHALL NOT claim delivery from an awaiting-confirmation result.

#### Scenario: Mail stub
- **WHEN** the configured stub accepts a code
- **THEN** it neither sends nor displays it; no public endpoint or synthetic mailbox is needed.

#### Scenario: Dependency failure
- **WHEN** the mail or cache write fails
- **THEN** the command does not report that issuance succeeded.
