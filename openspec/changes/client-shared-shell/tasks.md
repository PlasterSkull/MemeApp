# Tasks

## 1. Shared anonymous shell

- [x] 1.1 Make UI.Core expose only anonymous home and not-found shell routes; verify by route inventory and build.
- [x] 1.2 Mount the shared router in ServerHost with local assets and shared endpoint discovery; verify direct GET and refresh plus unsupported/private route denial in an isolated host.
- [x] 1.3 Preserve the mobile router, demo registration and local media provider; expose shared home and layout at `/shared`, test synthetic routing, build Windows and Android and record runtime skips.

## 2. Boundaries and integration

- [x] 2.1 Verify isolated synthetic service scopes and browser-launch failure/exception using fixtures in test-impl without real browser or account services.
- [x] 2.2 Verify no new private API exposure and no external shell assets; record command results and limits.
- [x] 2.3 Run OpenSpec strict validation and git diff --check; record exact base, head and evidence for independent review.

## Workflow follow-up

- Obtain independent review of the exact implementation commit before any pull request.
