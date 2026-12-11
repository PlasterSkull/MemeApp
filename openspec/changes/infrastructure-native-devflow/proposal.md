# Proposal

## Why

NativeHost developers need a safe way to evaluate experimental MAUI DevFlow inspection against the real Blazor Hybrid host without exposing diagnostics in production.

## What Changes

- Evaluate the published preview packages, CLI, platform support, and security properties before enabling diagnostics.
- If suitable, add narrowly scoped Debug-only DevFlow integration and document setup, verified behavior, and limitations.
- Verify Release excludes the diagnostic agent and DevFlow CDP; do not change production access, TLS, or product features.

## Capabilities

### New Capabilities

- `infrastructure/native-diagnostics`: Safe development-only diagnostics for the native host and their exclusion from Release.

### Modified Capabilities

None.

## Impact

The actual `src/dotnet/Apps/MemeApp.Apps.NativeHost` project, developer documentation, experimental package references, optional local tooling, and Windows and Android diagnostic workflows. No product behavior or backend integration is in scope. Related issue: https://github.com/PlasterSkull/MemeApp/issues/35.
