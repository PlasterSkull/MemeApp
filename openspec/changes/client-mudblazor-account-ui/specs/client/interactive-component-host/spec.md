# Spec Delta

## Purpose

Provide a consistent interactive component environment for the shared web
and native client shells without exposing account operations.

## ADDED Requirements

### Requirement: Shared interactive component environment
The existing web and native shells SHALL provide the services and assets needed
by their shared interactive components.

#### Scenario: Existing shell remains available
- **WHEN** a supported host renders its existing shared shell
- **THEN** the shell remains available without exposing an account endpoint.

### Requirement: Closed confirmation interaction
The shared confirmation component SHALL retain the existing closed account
form contract while using the selected component library.

#### Scenario: Confirmation input
- **WHEN** a user submits a four-digit code in the closed component
- **THEN** its supplied callback receives the code as text, including leading zeroes.

#### Scenario: Invalid or pending input
- **WHEN** the input is invalid or a callback is pending
- **THEN** the component does not submit invalid values or allow a duplicate submission.

#### Scenario: Unknown outcome
- **WHEN** the supplied callback throws or its returned task is cancelled
- **THEN** the component presents an unknown outcome without exposing exception details and blocks confirmation and resend for that instance.

### Requirement: No unauthorised account surface
This stage SHALL NOT expose a route or API for account authentication.

#### Scenario: Host is started
- **WHEN** either host starts with this stage enabled
- **THEN** it does not make the closed confirmation component a public account endpoint.
