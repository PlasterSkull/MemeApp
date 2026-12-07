# Spec Delta

## Purpose

Provide an anonymous shared shell in web and as an opt-in MAUI route, without removing the pre-existing experimental mobile client.

## ADDED Requirements

### Requirement: Shared anonymous navigation
The web host SHALL display the shared anonymous home at `/`. The MAUI host SHALL retain its existing home at `/` and display the shared home and layout at `/shared`.

#### Scenario: Anonymous home
- **WHEN** a user opens `/` on web or `/shared` on MAUI
- **THEN** the shared home content and layout are displayed without private data.

### Requirement: Unsupported routes are unavailable
The web host SHALL NOT expose the mobile prototype or private functionality through unsupported routes. The existing MAUI `/prototype` route SHALL remain available as an explicitly unsafe experiment, not a secure MVP.

#### Scenario: Direct unsupported request
- **WHEN** an anonymous web user directly requests or refreshes an unsupported or private route
- **THEN** no private or prototype content is returned and the route is reported unavailable.

#### Scenario: Existing experimental mobile client
- **WHEN** a MAUI user navigates to `/` or `/prototype`
- **THEN** the existing demo home or offline prototype is routed with its existing demo client and local media provider; these test-only features do not imply privacy or production readiness.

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
