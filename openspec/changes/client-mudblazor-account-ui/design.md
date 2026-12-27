# Design

## Context

`account-client-authentication` is an unmerged, closed-form dependency in
PR #59. UI.Core references Users contracts but not MudBlazor. ServerHost
mounts AppRouter in an interactive server render mode without prerender;
NativeHost mounts the same router in BlazorWebView. Neither currently configures
MudBlazor services or assets. The centrally listed 9.4.0 package contains
net8.0, net9.0 and net10.0 assets, not a net11.0 asset; compatibility with
this solution and runtime hosts is not established by that fact alone.

## Goals / Non-Goals

**Goals:** Introduce the owner's selected library through the actual shared
UI and hosts, beginning with a small closed confirmation component adaptation.

**Non-Goals:** A visible account route, account API, real authentication,
mail delivery, session/handoff design, global visual redesign or a new host.

## Decisions

- Start with the existing centrally pinned 9.4.0 package; add a UI.Core
  reference rather than invent a version or copy library source. Stop and
  report actual compatibility failures rather than silently upgrading.
- Register required services in the ServerHost and NativeHost composition
  roots and place only needed providers inside the shared interactive subtree.
  Include static assets in each actual host; do not assume one host's asset
  paths or render mode applies to another.
- Adapt the existing confirmation form first, keeping its HTML form and text
  code validation while using MudBlazor buttons. This minimizes changes to
  Enter and code parsing versus adopting a second form-validation model.
  Keep the existing direct Task-returning host callbacks and safe unknown
  outcome contract; library choice does not determine session recovery.
- Do not add a route or mount account forms in either host. Preserve POST
  fallback and the future-host obligation to prevent unsafe noninteractive
  submission; POST and absent input names are not security guarantees.
- Use synthetic in-memory callbacks and isolated loopback access only for
  optional manual inspection; no test projects, real services or user data.
  No production security or multi-platform readiness is inferred from this.

## Risks / Trade-offs

- [The net10 package asset may not work correctly under net11] → Build each
  actual target separately and report failures, warnings and skipped targets.
- [Provider placement, static assets or JS differ across hosts] → Keep
  providers in the interactive subtree and verify each accessible host;
  unresolved WebView, CSP and render-mode issues stay open.
- [Mud button or form semantics change behavior] → Inspect keyboard submit,
  busy, validation and cancellation manually in a closed synthetic host;
  keep screen-reader and actual-device checks open unless actually performed.
- [Raw fallback or account commands become reachable] → No routes or account
  registrations; inspect the diff and retain the separate security gates.

## Migration Plan

No persistent data migration or server rollout. Make the package, host and
component edits together on this task branch; rollback by reverting the
resulting change, not by deleting unrelated files. Review the exact head and
obtain the owner's personal approval before any MA-44 merge.
