# Spec Delta

## Purpose

Provide a consistent anonymous client shell across supported web and mobile hosts without exposing private data.

## ADDED Requirements

### Requirement: Shared anonymous navigation
The web and MAUI hosts SHALL display the same anonymous home and layout from the shared client UI.

#### Scenario: Anonymous home
- **WHEN** an anonymous user opens the home route in either host
- **THEN** the shared home content and layout are displayed without private data.

### Requirement: Unsupported routes are unavailable
The shell SHALL not expose prototype or private functionality through unsupported routes.

#### Scenario: Direct unsupported request
- **WHEN** an anonymous user directly requests or refreshes an unsupported or private route
- **THEN** no private or prototype content is returned and the route is reported unavailable.

### Requirement: Local shell assets
The shell SHALL load its required styling and scripts locally without third-party asset requests.

#### Scenario: Shell loads
- **WHEN** the anonymous shell is opened
- **THEN** its required assets come from the host or bundled application.

### Requirement: No implied authentication
The anonymous shell SHALL NOT provide registration, session, authentication, authorization, or private API access.

#### Scenario: Anonymous use
- **WHEN** an anonymous user navigates the shell
- **THEN** no authentication or access to private data is implied or granted.

### Requirement: Browser failure is contained
Failure of a browser-launch abstraction SHALL be handled without claiming registration or login success.

#### Scenario: Synthetic failure
- **WHEN** a synthetic browser adapter reports failure or throws
- **THEN** the operation reports failure without opening a real browser or transferring credentials.
