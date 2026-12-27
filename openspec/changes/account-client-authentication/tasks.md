# Tasks

## 1. Closed shared forms

- [x] 1.1 Add non-routable registration and sign-in components using current
  contract validation and host callbacks; inspect source for invalid-input
  handling, accessibility associations and absence of routes.
- [x] 1.2 Add a non-routable confirmation component preserving four-digit text
  and offering replacement-code callback; inspect source for error handling and
  credential disclosure.

## 2. Evidence and future integration

- [x] 2.1 Review the resulting diff for new routes, server connections, secret
  storage and unrelated edits; record that these static observations do not
  prove runtime behavior.
- [ ] 2.2 Verify accessibility and client behavior in suitable environments;
  record exact evidence and limitations without running or adding tests before
  owner direction. The targeted build is recorded separately in evidence.md.

## Workflow follow-up

- The complete MA-44 scope, including session policy, server boundary and
  native handoff, remains outside this closed UI stage.
- Independent review and any further tests require the applicable owner direction.
