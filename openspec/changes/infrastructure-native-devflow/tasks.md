# Tasks

## 1. Compatibility and safety

- [x] 1.1 Inspect matching published Agent, Blazor, and CLI preview versions and exact implementation; document target compatibility, listener exposure, and discrepancies with official guidance.
- [x] 1.2 Inspect local device, package, broker, and port ownership without modifying other users' state; document which checks are safe to run.

## 2. Conditional integration

- [x] 2.1 If the evaluated packages can satisfy the security constraints, integrate them into the actual NativeHost only for Debug and verify Debug restores and builds for available targets; otherwise record the blocker without enabling unsafe diagnostics.
- [x] 2.2 Verify the Release dependency graph and build outputs exclude the diagnostic agent and Hybrid CDP bridge; document commands and results.
- [x] 2.3 Document pinned versions, workspace-local CLI installation, secure setup, and observed platform limitations; verify examples against the actual CLI and package.

## 3. Integration validation

- [x] 3.1 Where safely available, exercise Windows and Android through the actual NativeHost and the CLI, including tree and screenshot; record separately any unverified capability.
- [x] 3.2 Where safely available, exercise Blazor Hybrid CDP and record evidence without sensitive content; preserve existing processes, apps, device data, and network settings.
- [x] 3.3 Validate the OpenSpec change, review the diff, and record exact build and runtime evidence with remaining risks for independent review.
