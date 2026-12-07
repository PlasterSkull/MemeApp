# Design

## Context

At base 29bd7158dcd91c23abff24173cb2aacd2bc33c4a, UI.Core contains AppRouter, AppLayout, Home and NotFound. ServerHost already references UI.Core but its root injects an unregistered Fusion auth helper and passes an undeclared SessionId; it references external Google Fonts. Mobile's root mounts a separate router discovering prototype pages and its composition root registers a loopback demo client. Mobile does not reference UI.Core. The prototype is retained, not a basis for shared routing.

## Goals / Non-Goals

**Goals:** One anonymous routing assembly, host-specific wrappers, local assets, isolated DI, observable direct-route behavior, safe synthetic checks.

**Non-Goals:** Registration, browser handoff implementation, identity, sessions, private access, offline library, production deployment, or migration of test/prototype source.

## Decisions

- Both host roots mount UI.Core AppRouter. Mobile references UI.Core and does not discover its own prototype pages. The server maps the shared assembly for HTTP routing separately from interactive router discovery. Alternatives retaining two routers risk divergence or accidentally exposing the prototype.
- Host-specific render mode stays in ServerHost; shared Razor components carry no server render mode. Mobile remains a BlazorWebView.
- Remove runtime reliance on Fusion auth and demo loopback from shell composition without deleting sources. The shell is anonymous; UI visibility is not an authorization boundary and no private endpoint is added.
- Use only local host/framework assets. No browser registration endpoint or actual browser launch in this change. A synthetic browser adapter exercises failed/exceptional results independently, under test-impl.
- Keep any per-scope state scoped, not static or singleton; verify separate synthetic scopes. Do not equate web circuits to MAUI scopes.

## Risks / Trade-offs

- [Unknown routes may reach a host fallback] → Test direct GET, refresh, unsupported and private routes and verify absence of sensitive content; an HTTP 404 is preferable.
- [UI gating mistaken for security] → No private API introduced; server-side authorization remains a future independent requirement.
- [MAUI build or device unavailable] → Record exact commands and limitations, never claim runtime verification based only on compilation.
- [Existing prototype disconnected] → Preserve files and data and explicitly report that the prototype UI is not reachable through the shell.

## Migration Plan

Apply only to the isolated branch; no data migration. Roll back by reverting the implementation commit, not by deleting data. Review the exact implementation SHA before any PR or deployment.
