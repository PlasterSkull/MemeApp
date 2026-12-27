# Spec Delta

## Purpose

Define the closed, shared account form components and their interaction states
as an initial stage of client account authentication in MemeApp.

## ADDED Requirements

### Requirement: Closed account forms
The shared client SHALL provide registration, sign-in and confirmation form
components without exposing them as public routes or connecting them to a live
account service in this stage.

#### Scenario: Stage deployed without integration
- **WHEN** this stage is included without a future explicitly approved integration
- **THEN** it creates no public account route or functional authentication endpoint.

### Requirement: Registration and sign-in inputs
The account forms SHALL accept registration login, email and password, or
sign-in identifier and password, and show invalid input without reporting
authentication success.

#### Scenario: Invalid fields
- **WHEN** a user submits invalid registration or sign-in input
- **THEN** the form shows a relevant error and does not report successful authentication.

### Requirement: Confirmation interaction
The confirmation form SHALL keep the entered code as text, including leading
zeroes, and support a request for a replacement code through its host-supplied
interaction contract.

#### Scenario: Invalid code
- **WHEN** the user enters a code that does not contain four ASCII digits
- **THEN** the form rejects the input without reporting success.

#### Scenario: Failed interaction
- **WHEN** the host reports an error, cancellation or unavailability
- **THEN** the form does not report sign-in or claim delivery of a code.

#### Scenario: Callback outcome unknown
- **WHEN** a host delegate throws or its returned task is cancelled
- **THEN** the form displays a generic unknown-outcome message without exception details.

#### Scenario: Confirmation outcome is unknown
- **WHEN** a confirmation or resend callback throws or is cancelled
- **THEN** the form retains an unknown-outcome warning and blocks input, confirmation and resend for that component instance.

#### Scenario: Recovery is unavailable
- **WHEN** the confirmation form is locked after an unknown outcome
- **THEN** it explains that a new sign-in and code are needed and that safe recovery is not yet available.

#### Scenario: Host reports a separate error
- **WHEN** the host supplies an error while the form has an unknown-outcome message
- **THEN** the host error remains visible as well.

#### Scenario: Callback in progress
- **WHEN** a form is waiting for its host callback
- **THEN** its input controls are disabled and cleared submitted secrets do not create validation errors.

### Requirement: Accessible forms
Account forms SHALL support keyboard navigation and associate inputs with
labels and errors readable by assistive technology.

#### Scenario: Validation feedback
- **WHEN** an input is rejected
- **THEN** its error is available to the user without exposing secrets.
