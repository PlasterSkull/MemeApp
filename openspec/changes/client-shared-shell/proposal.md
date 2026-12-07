# Proposal

## Why

Web and MAUI currently route through different assemblies and layouts. A common anonymous shell is needed before implementing browser registration or any authenticated client.

## What Changes

- Use UI.Core anonymous home and layout on web `/` and opt-in mobile `/shared`, with host-specific routing.
- Make unsupported web routes fail closed without exposing prototype or private functionality; retain existing mobile `/` and `/prototype`.
- Provide local shell assets and isolated host composition; exercise browser-adapter failure only using a synthetic fixture.
- Do not implement secure registration, session, authorization or private data. Retain the existing unsafe test-only prototype and its services.

## Capabilities

### New Capabilities

- `client/shared-shell`: Anonymous shared navigation across web and MAUI.

### Modified Capabilities

None.

## Impact

UI.Core and the existing ServerHost and Mobile projects are affected. Web discovers only shared routes. MAUI retains its own router, loopback demo client and local media provider, and adds `/shared`. Existing prototype features remain experimental and must use disposable test data. Issue: https://github.com/PlasterSkull/MemeApp/issues/13.
