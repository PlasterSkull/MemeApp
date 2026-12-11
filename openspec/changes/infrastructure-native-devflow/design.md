# Design

## Context

The existing NativeHost targets .NET 11 Android and Windows and already enables Blazor developer tools only under `DEBUG`. Microsoft describes DevFlow as experimental and labels both platforms in progress. The previous Aspire validation proves only the reported earlier app launch, not DevFlow or native-backend integration.

## Goals / Non-Goals

**Goals:** Evaluate a pinned matching preview set, use the actual NativeHost, and verify security and platform behavior with disposable test state where safe.

**Non-Goals:** Product features, production diagnostics, disabling TLS, changing firewall or global settings, or treating documentation as proof of platform behavior.

## Decisions

- Gate package references by MSBuild configuration as well as code by `DEBUG`; code guards alone do not prove that dependencies are excluded from Release. Verify resolved dependencies and output.
- Inspect the specific package implementation and listener binding before launching. If local-only exposure cannot be established, do not launch the agent. Prefer an opt-in Debug switch if unconditional Debug activation would expose development devices.
- Install the pinned CLI in a workspace-local tool directory instead of modifying global tools. Do not remove or stop an existing broker, device, package, process, or unrelated port forwarding.
- Treat Microsoft Learn's incomplete Blazor registration snippet and Android forwarding instructions as claims needing verification against the exact package and CLI, not as proven working commands.
- Document observed results independently for Windows, Android, native tree, screenshot, and Hybrid CDP. Avoid recording screenshots, credentials, application content, or dashboard URLs.

## Risks / Trade-offs

- Experimental package API and compatibility may differ from Learn → inspect exact package and restore/build before making claims.
- Debug agent can inspect and mutate application state → use only isolated data and trusted local interfaces; abort on uncertain exposure.
- Android deployment can overwrite an existing app → first verify the package identity is unused; otherwise skip deployment.
- Shared broker state and ADB forwarding may be owned by others → inspect first and do not overwrite or stop them.
- WebView remote debugging can expose private content → use an isolated test instance and never enable in Release.
