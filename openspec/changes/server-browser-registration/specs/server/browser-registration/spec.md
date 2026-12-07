# Browser registration

## Purpose

Allow a person to request an account in a browser and confirm control of its email address without exposing account existence or implicitly granting a session.

## ADDED Requirements

### Requirement: Browser registration request
The system SHALL offer accessible browser registration for email, login and password in two steps: an initial email-only request and a completion form where the holder of a valid emailed code chooses the final login and password. Initial requests SHALL NOT create an authenticatable account, reserve a login, or set or retain a password, password hash or other attacker-supplied account attributes.

#### Scenario: New details
- **WHEN** a person submits a valid new email
- **THEN** the system records a bounded pending email intent and requests confirmation delivery without creating an account or session.

#### Scenario: Invalid fields
- **WHEN** the person submits malformed fields or, on completion, a password that fails the published policy
- **THEN** the form displays actionable field errors without echoing the password.

#### Scenario: Attacker initiates victim registration
- **WHEN** an attacker requests registration for another person's email and supplies or attempts to supply a login and password
- **THEN** neither attacker-selected credential is retained or usable, and only a subsequent valid code submission with newly chosen credentials can create the account.

### Requirement: Generic account outcomes
The system SHALL give the same public response for valid-format new, existing, already-confirmed and delivery-failed registration or resend requests, without asserting delivery or account existence.

#### Scenario: Duplicate and unavailable delivery
- **WHEN** an existing account is submitted or mail delivery fails
- **THEN** the person sees the same status, wording and response category as for a new eligible request, including guidance to check mail or retry later.

### Requirement: Confirmation intent and consumption
The system SHALL require an explicit confirmation POST containing the email, a mailbox-delivered, high-entropy, time-limited email-bound code and the final login and password. It SHALL atomically validate and consume the code, create the uniquely identified account with the submitted password hash and confirmed email, and close the pending intent, without establishing a session.

#### Scenario: Safe link preview
- **WHEN** a mail client or scanner follows a confirmation GET
- **THEN** no account is created or confirmed and no challenge is consumed.

#### Scenario: Concurrent use
- **WHEN** two confirmation POSTs race with the same valid challenge
- **THEN** at most one transaction consumes it and creates the intended confirmed account with the credentials in that transaction.

#### Scenario: Failure or invalid challenge
- **WHEN** a challenge is expired, used, altered, bound to another account, or its transaction fails
- **THEN** the operation does not create or confirm any account or leave a consumed-but-uncreated partial commit.

#### Scenario: Conflicting login or failed transaction
- **WHEN** the chosen login is unavailable, credential validation fails or account creation rolls back
- **THEN** no account is created and the unexpired code remains usable for a fresh completion attempt.

### Requirement: Resend and confirmation feedback
The system SHALL permit bounded requests for another confirmation message and provide generic recovery guidance. While a code is live, anonymous registration or resend SHALL NOT invalidate, rotate or extend it, or reset its delivery budget; permitted redelivery SHALL use that same code.

#### Scenario: Retry
- **WHEN** a person requests resend or opens an unusable confirmation
- **THEN** the system offers a generic retry path without revealing whether the account exists or is confirmed.

### Requirement: Bounded challenge lifecycle
The system SHALL serialize issuance, resend, expiry and completion per normalized email, with a finite per-issuance delivery budget and cooldown, bounded retries and storage, and shared atomic limits. After expiry a permitted request SHALL create a fresh fixed-expiry code; consumed or expired codes SHALL remain invalid. Confirmed accounts SHALL NOT receive a new pending issuance.

#### Scenario: Flood and concurrent completion
- **WHEN** concurrent anonymous resends race with a live code or its completion
- **THEN** they do not invalidate or extend the code, exceed its budget or cause more than one completion; queued work for a completed issuance is suppressed where possible.

#### Scenario: Expiry and delivery failure
- **WHEN** delivery fails or the budget is exhausted and the live code later expires
- **THEN** the person receives generic guidance to retry later, and a permitted post-expiry request can issue a fresh code without accepting the old code.

### Requirement: Confirmed email admission
The system SHALL prevent an unconfirmed account from being authenticated by any sign-in mechanism introduced or enabled by this change; confirmation SHALL NOT itself establish a session or authorize private data.

#### Scenario: Unconfirmed identity
- **WHEN** an unconfirmed account attempts sign-in through a supported boundary
- **THEN** authentication fails without disclosing confirmation state.

### Requirement: Request and navigation protection
The system SHALL require HTTPS for deployed account operations, protect state-changing browser requests from CSRF, and restrict redirects to fixed local destinations.

#### Scenario: Forged form or redirect
- **WHEN** a form POST lacks valid CSRF protection or supplies an external or malformed redirect
- **THEN** the operation is rejected or redirected only to a fixed safe local destination, with no external redirect.

### Requirement: Challenge confidentiality
The system SHALL prevent account secrets and confirmation challenges from appearing in application logs, telemetry, URLs, referrers or third-party resources and SHALL mark confirmation pages non-cacheable. Any redelivery copy SHALL be encrypted with protected keys, access-controlled and time-bounded; verifier storage and encrypted delivery storage SHALL be separate.

#### Scenario: Challenge page
- **WHEN** a confirmation page is accessed
- **THEN** it uses no third-party resources, sends a no-referrer policy and no-store cache policy, and accepts a manually entered code rather than placing it in the URL.

### Requirement: Abuse and isolation
The system SHALL enforce bounded registration, resend and confirmation attempts by network, email and challenge dimensions and global capacity, with shared atomic enforcement across replicas, without trusting client-supplied identity for authorization. It SHALL fail closed when enforcement is unavailable and SHALL NOT claim immunity to denial of service.

#### Scenario: Excess requests
- **WHEN** a caller exceeds a configured limit
- **THEN** requests are bounded with a generic retry response and no account-specific disclosure.

### Requirement: Synthetic-only verification
The implementation SHALL provide isolated synthetic mail and data fixtures without real credentials, addresses or external delivery, and SHALL NOT expose the registration service to real users until the deployment security gates have been independently verified.

#### Scenario: Fixture mail failure
- **WHEN** synthetic delivery fails after a pending email intent is created
- **THEN** the public response stays generic; a permitted resend before expiry redelivers the same live code within its existing budget and cooldown, without invalidating or extending it, or a permitted request after expiry creates a fresh intent and code. No account is created until an explicit valid mailbox-code completion atomically consumes the code and creates the confirmed account.
