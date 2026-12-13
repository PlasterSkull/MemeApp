# Tasks

## 1. Server implementation (source present, not runtime evidence)

- [x] 1.1 Add Users persistence and standard Fusion auth; reference PostgreSQL and Redis in the AppHost without starting resources.
- [x] 1.2 Implement unique login/email, password hashing, local sign-up and resumption of unconfirmed registration.
- [x] 1.3 Implement local sign-in and separate registration/sign-in confirmation handlers; bind and conditionally consume the active issuance.
- [x] 1.4 Add typed mail and cache contracts, one mail stub and the Redis adapter. Remove the synthetic registration path; leave public account endpoints closed.
- [x] 1.5 Document the accepted MVP limitations and open decisions on session lifecycle, delivery, storage and Fusion journals.

## 2. Validation

- [x] 2.1 Build the changed solution and run applicable local checks; record failures and gaps separately from source completion.

### Deferred to client integration — not verified by archiving

The [integration plan](../../../../docs/global-plans/account-integration-plan.md) carries the
remaining acceptance checks: sections 1–2 for 2.2, sections 2–3 for 2.3 and
section 4 for 2.4. Keep them open until there is evidence from the appropriate
fixture. For 2.2, offline DI resolution and serialization passed; admission
using a session from a trusted server context remains unverified.

- [ ] 2.2 Verify DI, serialization round trips and trusted-session admission before exposing commands.
- [ ] 2.3 With separately approved isolated PostgreSQL/Redis fixtures, verify expiry, spent guesses, reissuance, wrong session/purpose, concurrent confirmation, rollback and identity matching.
- [ ] 2.4 Verify replicated invalidation on two hosts and behavior after a lost response. Do not infer this from a build or an in-memory model.

### Intermediate check — 2026-12-12, MA-40 working tree

`dotnet build MemeApp.slnx -m:1 --no-restore` (SDK 11.0.100) passed after
enabling private constructor access for MessagePack and narrowing the Identity
import in the sign-in handler. After removing the redundant package references,
`dotnet build MemeApp.slnx -m:1` passed with zero warnings and zero errors.
A standalone in-memory check wrote both confirmation commands through Fusion's
default `DbOperation` serializer and restored them from `CommandData` via
`ToModel()`. Both preserved the concrete command type, session and leading-zero
code. That first check did not include invalidation calls or resolve the backend.
`openspec validate --all --strict` passed for the six changes active at that time. Syntax parsing
passed for all 34 changed C# files; 10 changed project/solution XML files parsed.
No application, database, Redis or mail service was started. No end-to-end
account behavior was verified.

### Independent follow-up

The Users/Mail/Redis modules resolved the real backend proxy without starting a
host. Fusion's `DbOperation.ToModel()` restored `ConfirmSignUpCommand` and the
proxy-captured `GetAsync(MemeUserId)` call from their separate binary payloads,
including IDs outside the Int32 range. This verifies the operation format, not a
database commit or replay on another host. After archiving, strict OpenSpec
validation passed for four active changes and the main account spec.
