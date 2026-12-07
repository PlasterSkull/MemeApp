# Design

## Context

At base 29bd7158dcd91c23abff24173cb2aacd2bc33c4a, UI.Core contains AppRouter, AppLayout, Home and NotFound. ServerHost already references UI.Core but its root injects an unregistered Fusion auth helper and passes an undeclared SessionId; it references external Google Fonts. Mobile's root mounts a separate router discovering prototype pages and its composition root registers a loopback demo client. Mobile does not reference UI.Core. The prototype is retained, not a basis for shared routing.

## Goals / Non-Goals

**Goals:** Shared anonymous components, host-specific routing, local assets, observable direct-route behavior, safe synthetic checks, and preservation of the experimental mobile path.

**Non-Goals:** Registration, browser handoff implementation, identity, sessions, private access, offline library, production deployment, or migration of test/prototype source.

## Decisions

- ServerHost mounts UI.Core AppRouter and maps its assembly for HTTP routing. MAUI retains its own router, `/` and `/prototype`, and mounts shared Home with shared AppLayout at the opt-in `/shared` route; no mobile assembly is mapped by web.
- Host-specific render mode stays in ServerHost; shared Razor components carry no server render mode. MAUI retains LocalMediaWebView for registered prototype media.
- Server shell removes reliance on Fusion auth. MAUI retains its existing Fusion demo loopback registration for its `/` demo. The shared shell is anonymous; UI visibility is not an authorization boundary and no private endpoint is added.
- Use only local host/framework assets. No browser registration endpoint or actual browser launch in this change. A synthetic browser adapter exercises failed/exceptional results independently, under test-impl.
- Keep any per-scope state scoped, not static or singleton; verify separate synthetic scopes. Do not equate web circuits to MAUI scopes.

## Risks / Trade-offs

- [Unknown routes may reach a host fallback] → Test direct GET, refresh, unsupported and private routes and verify absence of sensitive content; an HTTP 404 is preferable.
- [UI gating mistaken for security] → No private API introduced; server-side authorization remains a future independent requirement.
- [MAUI build or device unavailable] → Record exact commands and limitations, never claim runtime verification based only on compilation.
- [Existing prototype disconnected] → Restore the mobile router, demo DI and media provider; verify router rendering with synthetic services and record device-runtime limitations. The prototype is unsafe and test-only.

## Migration Plan

Apply only to the isolated branch; no data migration. Roll back by reverting the implementation commit, not by deleting data. Review the exact implementation SHA before any PR or deployment.
