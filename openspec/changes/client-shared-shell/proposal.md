# Proposal

## Why

Web and MAUI currently route through different assemblies and layouts. A common anonymous shell is needed before implementing browser registration or any authenticated client.

## What Changes

- Use the existing UI.Core router, layout and anonymous pages from both hosts.
- Make unsupported routes fail closed without exposing prototype or private functionality.
- Provide local shell assets and isolated host composition; exercise browser-adapter failure only using a synthetic fixture.
- Do not implement registration, session, authorization, private data, or remove prototype source.

## Capabilities

### New Capabilities

- `client/shared-shell`: Anonymous shared navigation across web and MAUI.

### Modified Capabilities

None.

## Impact

UI.Core and the existing ServerHost and Mobile projects are affected. Web direct requests need explicit route discovery; MAUI currently routes the prototype assembly and registers an anonymous loopback demo client. Existing prototype source and data remain intact. Issue: https://github.com/PlasterSkull/MemeApp/issues/13.
