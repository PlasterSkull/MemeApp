# Tasks

## 0. Closed outcome vocabulary

- [x] 0.1 Add an internal, unused client outcome vocabulary for the five
  proposed outcomes in UI.Core, with unknown as the default; build UI.Core
  and inspect that no host, session, network or component is connected.
  This task does not complete or bypass any security or integration gate.

  Historical evidence for 0.1: UI.Core `dotnet build --no-restore` succeeded
  with zero warnings and errors, and a source search then found the type only
  at its declaration. No tests were added or run. The later 0.2 makes it public
  and uses it in a closed flow; the enum alone does not validate values.

- [x] 0.2 Compose the existing registration, sign-in and confirmation forms
  into a non-routable client flow with host-supplied typed callbacks, explicit
  stage-appropriate outcomes and a local unknown-outcome lock. Build UI.Core
  and inspect with synthetic callbacks; do not connect a backend or claim
  session security. Public exposure and all server gates remain open.

  Evidence: UI.Core build succeeded with zero warnings and errors. A temporary
  loopback-only browser host with synthetic callbacks and in-memory Data
  Protection exercised sign-in and registration to code entry, a synthetic
  confirmed result, and an unrecognized confirmation result that blocked
  the local flow. No account backend or shared service was connected. Reload
  resets local state; real sessions, security, accessibility, actual Web/MAUI
  hosts, errors and all possible races remain unverified. No tests ran.
  A later manual inspection in the same kind of synthetic host observed the
  delivery-not-confirmed text as `role=status`, rather than an error alert.

- [x] 0.3 Add a non-routable ServerHost component and adapter that call the
  existing Users commands through Fusion, preserve the returned confirmation
  purpose, and accept a session only through an initialized resolver. Build
  ServerHost without registering or mounting them; record missing dev-host
  composition and unresolved session, mail and journal limitations.

  Evidence: `dotnet build` of ServerHost with `--no-restore` succeeded with
  zero warnings and errors. The component has no route and is not mounted;
  no Users service, database, Redis or mail was run. The adapter and actual
  session observation have not been exercised. Confirmation uses Fusion's
  cached `IAuth` observation, not a proven authoritative security boundary.
  The existing mail sender is a stub and resend is not wired.

- [x] 0.4 Distinguish a definite wrong-code rejection from an unknown
  confirmation outcome while preserving the local Users command signatures.
  Build ServerHost and inspect the typed path and remaining fail-closed paths;
  do not change routes or run tests or shared services.

  Evidence: ServerHost build succeeded with zero warnings and errors. Static
  inspection shows that only the typed mismatch exception maps to `Rejected`;
  update failures, no matching row and other exceptions remain unknown. In a
  synthetic loopback browser host, a simulated rejection left the form enabled
  and a subsequent simulated confirmation advanced the UI. Neither the Users
  operation nor the adapter was exercised against a real backend; attempt
  limits, concurrent confirmations and cross-host behavior remain unverified.

- [x] 0.5 Distinguish consumption of the final code attempt from a rejection
  with attempts remaining, map the typed exhaustion outcome and stop retry in
  the closed UI; build ServerHost and inspect the synthetic UI without running
  tests or shared services. Concurrent and transactional behavior is not
  proven by a build.

  Evidence: ServerHost build succeeded with zero warnings and errors. A
  loopback-only browser host with synthetic callbacks displayed the exhausted
  message and removed the confirmation form; no backend was connected. The
  two conditional database updates, exception propagation and concurrent
  behavior have not been executed against PostgreSQL. No tests were run.

- [ ] 0.6 Prepare an opt-in local ServerHost composition for Users/Fusion,
  with a fixed local development code and a circuit-scoped session candidate.

  Earlier partial evidence: the separate experimental Web SDK host and linked sources
  have been replaced by an explicit `MEMEAPP_LOCAL_ACCOUNT_MODE=1` composition
  in ServerHost. It provides the local route `/__local_account` on a loopback
  listener and suppresses matching that route in the normal composition. The
  dev component rejects a non-example.invalid registration address before
  invoking the Users adapter and shows a local explanation; the mailbox also
  rejects such addresses. Empty configuration and explicit connection strings
  do not prove isolation: loopback and the database prefix do not establish that
  PostgreSQL or Redis is temporary or private. Do not run this mode until
  independently isolated resources are established. Route suppression, the
  guard and its message, circuit session transfer and reconnect, Fusion journal
  confidentiality, database operations, mailbox behavior and end-to-end
  sign-in have not been runtime verified. No tests or services were run.

  Later isolated manual evidence: ServerHost ran against newly created
  PostgreSQL 16.11 and Valkey 8.1 containers with `network=none`, no published
  ports, and an ephemeral loopback relay using `docker exec` into only those
  containers. A temporary helper used EF `EnsureCreated` on the new database;
  this does not verify a migration path. The guarded non-example.invalid
  registration showed its explanation, created no user, and the explanation
  disappeared when switching to sign-in. Adding the missing Razor event import
  made the local mailbox button respond. A synthetic registration reached the
  completed confirmation state, and a fresh browser session then reached the
  completed sign-in confirmation state using the local mailbox. This is a
  narrow manual observation, not proof of authoritative auth, security,
  reconnect, expiration, logout, error recovery or production behavior.
  Confirmation of registration also signed in its session, matching the
  owner's choice of immediate sign-in without another password or code.
  The earlier statement that the owner wanted another interactive sign-in was
  incorrect. Attempting a new sign-in in that same session produced unknown;
  retaining the session after restart has not been established.
  Normal-host route suppression remains untested. No tests were run.

  Created and retained resources: stopped containers
  `ma44iso-641b12234ddd-pg` and `ma44iso-641b12234ddd-cache`, Docker volume
  `8a36a4c035d7063295dc0005ed61ec901a9a248538f615e5ea5eaca6722ef2ab`,
  and temporary helper, relay, manifests and host output under
  `C:\Users\IvN\AppData\Local\Temp\opencode`, plus Orca isolated browser
  profile `81a37aa5-561a-437c-96a0-6a1ba239bf14` and its diagnostic capture.
  These may contain synthetic
  account data or Fusion journal material; do not treat them as safe for
  publication or remove them without permission. The temporary host and relay
  were stopped; no pre-existing services were touched.

  Follow-up isolated manual observation: after a rejected non-synthetic
  registration address, switching to sign-in and back removed the old
  explanation. A new synthetic registration and its confirmation reached the
  completed state; reloading the same browser session showed the already
  signed-in message without another password or code. After restarting only
  ServerHost, with PostgreSQL and Valkey still running and the browser cookie
  retained, the message was observed again on the new loopback port. This is
  one local host-restart observation using Fusion's cached `IAuth`, not proof
  of authoritative authentication, browser or device restart, expiry, logout,
  reconnect, or the required 30/90 policy. The submit-time already-signed-in
  outcome was not separately exercised, and normal-host route suppression
  remains untested. No tests were run.

  Additional retained resources: stopped network-none containers
  `ma44iso-8ead64de533d-pg` and `ma44iso-8ead64de533d-cache`, Docker volume
  `69e427278c1ffb4a4037c4451a6097d544481576b4c81bf2773b0a403c728e99`,
  isolated Orca browser profile `529ae883-336c-43ba-beb1-236aa2e48ef6`,
  and temporary relay manifest and host output under the same opencode
  temporary directory. They may contain synthetic sensitive or journal
  material and are not for publication; they were not deleted. The host,
  relay and new containers were stopped, leaving earlier resources untouched.

  Reactive local follow-up: `ComputedStateComponent` observes the scoped
  Fusion `IAuth.GetAuthInfo` result, and the dev-only current-session sign-out
  uses `Auth_SignOut` without a kick-all option. In one isolated manual run,
  two live circuits shared a browser session: registration confirmation in one
  updated the other to the existing-session notice without reload, and local
  sign-out in the other returned the first to its form without reload. A
  second registration while the first circuit had an unsubmitted different
  identifier replaced that form with the notice that another attempt or
  account switch is not confirmed. This did not exercise a submitted
  overlapping attempt, account change while already authenticated,
  forced revocation, different device sessions, reconnect, multiple hosts or
  authoritative freshness. The current account identifier was added after
  that run and was only build-checked. No tests were run.

  Additional retained resources: stopped network-none containers
  `ma44iso-fcd9cce07327-pg` and `ma44iso-fcd9cce07327-cache`, Docker volume
  `4b37507c770640a45345c4b73dd26c249fb43ee29146d3d47ed3620181e3ffa7`,
  isolated Orca browser profile `2308b047-6d5f-42b5-91d6-7ddef7fe5365`,
  and temporary relay manifest and host output in the opencode temp directory.
  These may contain sensitive synthetic account or journal material and were
  not deleted; the host and relay were stopped.

  Earlier local mailbox follow-up: the displayed code is cleared as the address is
  edited, on any new local mailbox message, and when local sign-out is
  initiated; a Fusion-observed authentication context change recreates the
  panel. The mailbox assigns in-memory message revisions and the panel shows
  only messages newer than its context baseline, so reopening after sign-out
  or a remount does not redisplay an older code. This deliberately prevents
  reading a still-valid message issued before the panel mounted, including
  after a reload; recovery for that situation is not implemented. Notification
  and display are asynchronous and are not an attempt-binding or security
  boundary.

  In a local manual run against newly created network-none PostgreSQL and
  Valkey, synthetic code display disappeared after an address edit, another
  circuit's new message, and sign-out; reopening after sign-out or remount did
  not redisplay the previous message. A new message for the same synthetic
  address after the context reset was then displayed and its confirmation
  reached the observed signed-in state; its code disappeared on that state
  change. Different-address notification was observed while a code was
  visible; same-address replacement while a code was visibly open, concurrent
  delivery and reconnect were not separately verified. A temporary diagnostic
  run enabled detailed circuit errors before entering account data, then the
  setting was removed. No automated tests were added or run.

  Additional retained resources: stopped network-none containers
  `ma44iso-8238ef98afe3-pg` and `ma44iso-8238ef98afe3-cache`, Docker volume
  `53a812bdc2d1cd192f857d3ae4db363df2d5be8a39d1910481dfb12e47e51c03`,
  isolated Orca profiles `bad108a2-c5a9-4e48-850c-9664d6dca6b9` and
  `58498fb1-7862-4b4d-ba4f-457e2b70149b`, plus the temporary relay manifest
  and host outputs in the opencode temp directory. These may contain sensitive
  synthetic or journal material and were not deleted; the host and relay were
  stopped and earlier resources were left untouched.

  Later local recovery follow-up: the explicit dev composition reads the
  current session's unexpired pending Users challenge and matches its
  actual challenge ID and address to an in-memory delivered message. The
  sender contract now supplies that ID and signals readiness only after the
  existing cache write succeeds. A remounted form can resume its actual
  confirmation purpose when that message is available; before a restored
  confirmation it rechecks the challenge, and an in-memory per-challenge
  guard suppresses it while a result is unresolved or after local sign-out.
  Only a definite rejected attempt reopens it. This supersedes the earlier
  revision-floor behavior that made every pre-remount message unavailable.
  The selected message is hidden on its observed expiry; this uses the local
  process clock and is not authoritative session policy.

  On new isolated network-none PostgreSQL and Valkey, synthetic manual
  inspection on the final code observed the restored confirmation form and
  matching mailbox message after reload and successful confirmation; a
  definite wrong-code rejection remained retryable after a second reload.
  An earlier intermediate build also rejected a wrong synthetic address.
  A separate synthetic challenge had its expiry shortened in
  the isolated database before opening the message, and the visible code was
  cleared at that deadline with an expiry notice. No tests were run. The local
  guard and mailbox are volatile, lost-reply recovery is not durable, a
  precheck is not atomic with the existing confirmation command, and
  concurrent replacement, expiry changes after display, cross-process races,
  reconnect and journal confidentiality remain unverified. Mailbox readiness
  is not proof of delivery or of an authoritative security boundary.

  Additional retained resources: stopped network-none containers
  `ma44iso-bee6a7d93777-pg` and `ma44iso-bee6a7d93777-cache`, Docker volume
  `191485c68c06a6699edd260f053d0fd819c5d22ba04b15e7d879c15e2ae21fdc`,
  isolated Orca profile `8d60695c-182a-4b6f-8e8b-c40fa91abf53`, and temporary
  relay manifest and host output in the opencode temp directory. They may
  contain sensitive synthetic account or journal material and were not
  deleted; the host and relay were stopped and earlier resources were left
  untouched.

  Fixed-code local follow-up: the owner chose one predetermined code for the
  local dev flow. The opt-in bootstrap requires an explicitly Development
  process environment, `MEMEAPP_LOCAL_ACCOUNT_MODE=1`, isolated connection
  settings and a valid four-digit `MEMEAPP_DEV_CONFIRMATION_CODE`. Users
  normally uses the random generator; the local module alone replaces it.
  The value is supplied by the developer, not committed or printed. The
  former in-memory mailbox and its display were removed, the no-delivery mail
  stub and original contract restored, and a smaller in-memory tracker keeps
  local in-flight and sign-out coordination without storing codes. It remains
  volatile and is not durable fencing; the fixed code is not a production
  security control. Changing the configured value across a restart can leave
  an existing challenge with a different verifier.

  Manual evidence: a Production process with the local flag refused startup
  before dependencies were contacted. With newly created isolated network-none
  PostgreSQL and Valkey and one synthetic configured code, registration
  accepted the configured code after one definite incorrect attempt and a
  reload, and a subsequent interactive sign-in accepted the same configured
  value. On separate synthetic registrations, an artificially expired
  challenge did not sign in, and an artificially reduced final attempt
  produced exhaustion on a wrong code. These observations do not verify
  production generator behavior at runtime, all five natural attempts,
  concurrency, reliable mail, session security, journal confidentiality or
  30/90 policy; no tests were run. The temporary generator initially failed
  under Windows PowerShell before starting the host and was replaced by a
  synthetic-only value source for the manual run.

  Additional retained resources: stopped network-none containers
  `ma44iso-c5ad0cdb603e-pg` and `ma44iso-c5ad0cdb603e-cache`, Docker volume
  `6cdd87d4226c64535fa207faa1e7735cb9edcebd31346cafaed889b66c302064`,
  isolated Orca profile `0c76aef5-6be1-48d6-b8b4-257ec6ad2d9a`, temporary
  relay and host manifests and outputs. A stopped loopback-only in-memory
  handoff process transported only the synthetic configured value without
  printing it. These artifacts may contain sensitive synthetic or journal
  material and were not deleted; earlier resources remain untouched.

  Ambiguous local pending follow-up: the reader can return both active
  purposes; a freshly initiated flow uses the purpose returned by Users, while
  a reload with multiple locally available messages offers an explicit
  purpose-and-address selection and rechecks the selected challenge. Local
  sign-out retirement and in-flight confirmation leases are separate; an
  earlier rejection releases only its own lease and cannot clear retirement.
  These are volatile local mechanisms, not durable fencing or atomic binding.

  In a new isolated synthetic run, a pending registration survived ServerHost
  restart while its in-memory mailbox was lost; signing in as another already
  verified synthetic user in the same session produced two active purposes
  and that newly initiated sign-in reached its observed signed-in state.
  In another session with two locally available messages, reload displayed
  both choices and selecting the sign-in choice completed confirmation. The
  rejected-confirmation versus sign-out interleaving was inspected in code
  but not exercised concurrently. No tests were run. Server-side replacement
  between precheck and confirmation, lost replies, cross-process behavior,
  expiry and authoritative security remain unproven.

  Additional retained resources: stopped network-none containers
  `ma44iso-6f17584fea41-pg` and `ma44iso-6f17584fea41-cache`, Docker volume
  `be039c21600e8143ead0374138ff52639b82864042b4d84716667ea68ae989f5`,
  isolated Orca profiles `410a7242-3023-424b-9714-0b10d928204c`,
  `b9bf54f4-eef0-4fbc-9815-f9546fd7195f` and
  `83c9c622-f551-4901-80a1-e7d8eb8218c1`, plus temporary relay and host
  manifests and outputs. A temporary loopback-only in-memory HTTP handoff
  transferred a generated synthetic credential between isolated profiles
  without printing it; that process was stopped, its source and manifest
  remain, and it was not an authentication feature. These artifacts may
  contain sensitive synthetic or journal material and were not deleted.

- [ ] 0.7 Develop a separately limited local 30/90 admission slice. The
  prototype below is not a protected endpoint and does not complete 2.3.

  Earlier foundation: the Users EF model contains a local generation
  record with a session digest, subject, origin, last activity and revocation
  flag. An unregistered admission class reads the generation and Fusion
  session rows under database row locks, checks the subject and deadlines
  against PostgreSQL time, and can update activity or mark its own record
  revoked. There is no trusted generation creation or host registration,
  no operation is wrapped, and neither a UI timer nor computed auth is an
  authorization boundary. Ordinary Fusion sign-out does not call this
  revocation method; its atomicity with sign-out is not established.
  Existing databases need a deliberate schema migration before any use.
  The ServerHost build passed; database behavior, lock ordering, clock
  rollback, persistence and concurrent execution have not been checked.
  This foundation is not a claim that local or production sessions enforce
  30/90. If later integrated, only explicit admitted user actions can
  extend activity; an admitted downstream failure could still extend it and
  an operation already admitted could finish after logout. No protected
  actions are covered yet.

  Local follow-up: confirmed sign-up and sign-in initialize a generation
  in the Users operation context after the database session is matched to
  the confirmed account. The opt-in local page offers one protected user
  action, "show local profile", which reads the session and generation
  directly under Users database locks, checks 30/90 against database time,
  updates activity on admission and then reads that subject's profile.
  The local sign-out first marks that generation revoked, then invokes
  Fusion sign-out; these are two commits, so a failed second step leaves
  admission revoked but may leave Fusion's cached signed-in display.
  Old sessions with no generation fail admission until another confirmed
  sign-in; sign-out and reauthentication are needed after expiry.
  No other endpoint or Memes operation is covered. An admitted read can
  finish after logout, an unsuccessful downstream read can extend activity,
  and neither cross-domain atomicity nor production readiness is claimed.
  This does not complete strict task 2.3.

  New disposable Users databases may be initialized from the current EF
  model. For an existing isolated development database, the operator can
  review and apply `src/dotnet/Domains/Users/MemeApp.Users.Core/Database/local-session-generation.sql`
  once; it creates only the new table and is not an automatic reset or a
  reviewed production migration. A pre-existing incompatible table is not
  silently accepted. No existing database was migrated for this check.

  Manual observation on freshly created network-none PostgreSQL and Valkey:
  after a confirmation initially failed, a tracked-session read was replaced
  with an untracked database read; the same synthetic pending registration
  then confirmed after host restart and created a generation. The profile
  action succeeded after another host restart, extended artificially aged
  last activity without moving the origin, rejected an artificially aged
  31-day inactivity and, separately, an artificially aged 91-day origin
  with recent activity; local sign-out set the revocation flag and a later
  interactive sign-in succeeded. These are narrow manual observations, not
  validation of exact boundary instants, failed commits, transaction
  rollback, concurrency, clock regression or other clients. No tests ran.
  Retained resources include stopped containers
  `ma44iso-092751746bbf-pg` and `ma44iso-092751746bbf-cache`,
  volume `ce67e385fe0b44dbb111319eb29152b8203bf21fe74c2c530e50ea7ae7fa8fe2`,
  isolated profiles `8fc27e87-300d-4f49-a943-f1bf116325d4` and
  `698ad318-020b-4d60-a3cd-73b3d8e7d62d`, and temporary files prefixed
  `ma44iso-092751746bbf` under the opencode temp directory; these may
  contain synthetic account data or journal material.

  UX follow-up: local Fusion identity observation is labelled separately
  from the admission check. An expired or not-admitted profile request
  clears the displayed profile and explains that local sign-out and a new
  password-and-code sign-in are needed; a database or profile-read error
  instead reports that expiry is unknown. A display-only timer derived
  from the last successful admission clears the profile when that
  admission's estimated remaining lifetime passes; it is not authorization,
  does not detect earlier server-side changes, and does not replace the
  database check for each request.

  On new network-none PostgreSQL and Valkey, a synthetic profile was
  displayed, then an artificially expired origin caused a new request to
  clear it and show the reauthentication hint. An artificially near
  absolute deadline caused the display-only timer to clear the profile;
  after restoring a valid synthetic deadline and displaying it again,
  stopping only that new PostgreSQL container caused the next request to
  clear the profile and report an unknown status rather than expiry.
  No tests ran. Retained resources: stopped containers
  `ma44iso-45d825ddefef-pg` and `ma44iso-45d825ddefef-cache`, volume
  `9dd72912f1936aa586dcbd8c80b542e12ad0f8e27afb0bf2416669fffc558e65`,
  isolated profile `3f3c7b9b-6a26-4fe2-a18c-932bae7601c0`, and
  temporary files prefixed `ma44iso-45d825ddefef`.

  Known unresolved race: local sign-out and the Fusion sign-out are separate
  commits, the UI tracker is not a Users transaction fence, and an earlier
  in-flight confirmation can still create an unrevoked generation after
  logout. A revoked-generation prohibition alone would also prevent a
  legitimate subsequent sign-in using the same Fusion session; resolving
  this requires a durable distinction between a retired attempt and a new
  authenticated generation. No protection from that race is claimed.

  Local profile logout follow-up: beginning the local sign-out synchronously
  suppresses and clears the current profile component, cancels its pending
  request when possible, and rotates the component instance so a late result
  from the old instance cannot redisplay the profile after a failed sign-out.
  This is circuit-local UI handling, not a server-side or cross-host fence;
  the late confirmation race described above remains open.
  A manual synthetic session on freshly created network-none PostgreSQL and
  Valkey displayed its profile, then the newly created PostgreSQL container
  was stopped before clicking sign-out: the UI reported that sign-out could
  not be confirmed and the previously displayed profile was absent.
  This exercised database unavailability before Fusion sign-out, not a
  Fusion sign-out failure or a deliberately delayed profile response.
  No tests ran. Retained resources: stopped containers
  `ma44iso-086ac9ce26b2-pg` and `ma44iso-086ac9ce26b2-cache`, volume
  `3e5002922300ef4e322b23f6bff21b4f0010ea6f26efa9d9ed645fde4509fb57`,
  isolated profile `9cc13672-0d5a-4fdc-8e1e-e47ee159cf55`, and
  temporary files prefixed `ma44iso-086ac9ce26b2`.

## 1. Decisions and review gates

- [ ] 1.1 Obtain independent security review of the proposed result mapping,
  scoped session binding, each HTTP/circuit/reconnect operation, adapter
  inventory and noninteractive fallback, including validator replacement;
  record findings and a decision for each before implementation.
- [ ] 1.2 Design and review durable recovery fencing, transaction ordering,
  attempt identity before issuance, challenge replacement, crash recovery,
  cross-host races, session retirement and lost replies; verify same Users
  operation scope and shard, account-first lock order, nested rollback,
  retries and journal behavior and record fail-closed invariants.
- [ ] 1.3 Review and verify the delegated pre-commit origin, deadline admission,
  qualifying activity, clock failover, external effects and device-only
  revocation against the owner-selected 30/90 limits; record results.
- [ ] 1.4 Review code-verifier, journal, throttling, error disclosure and mail
  risks; inventory serialization, logs, traces, exports, backups and retention,
  including sanitizer-off behavior, and record remediation and exposure gates.

## 2. Closed implementation, only after gates and explicit apply

- [ ] 2.1 Implement outcome-aware client state and server-owned session
  adapter without public routes; build affected projects and inspect the diff
  for session IDs, secrets, fallback and accidental backend exposure.
- [ ] 2.2 Implement reviewed fenced unknown-confirmation recovery and
  device-only session lifecycle; document secure original-generation binding,
  idempotence, tombstone retention bounds, storage and rollback and build
  affected projects without accessing existing services.
- [ ] 2.3 Implement and document authoritative 30/90 enforcement and
  revocation consistency; build and record limitations without treating
  cookie expiration as authorization.

## 3. Integration gates

- [ ] 3.1 With separately authorized isolated services and synthetic data,
  validate issuance reply loss, cross-device replacement, missing results,
  both commit/recovery orderings, repeated recovery after lost replies, crash,
  mail uncertainty and retirement, changed cookie without a binding,
  two hosts, reconnect, validator failure, expiry/commit race, clock rollback,
  failover, concurrent revoke and device logout; record evidence and failures.
- [ ] 3.2 With explicit owner direction on tests, create or run only the
  authorized regression coverage; until then leave this task open.
- [ ] 3.3 Review actual Web runtime, accessibility, CSP, CSRF, fixation,
  trusted context, safe fallback, sensitive logging and serialization with
  sanitization enabled and disabled using synthetic data; record independent
  findings and keep routes closed until all applicable gates pass.
- [ ] 3.5 Inventory each protected operation and DbContext, including Memes;
  document and verify its own atomicity or downstream fencing and keep every
  operation without a proven boundary closed.
- [ ] 3.4 Select and separately review native browser-to-app handoff and
  platform binding before any MAUI authentication exposure; verify on
  authorized isolated devices and document unsupported targets.

## Workflow follow-up

- The enum and non-routable callback-based client flow are implemented. The
  owner allows incremental closed-dev work without treating public-deployment
  gates as prerequisites for every step; actual integration, review and
  exposure requirements above remain open.
- No shared services, tests or production rollout are authorized by this plan.
- Obtain independent review of the exact implementation SHA and the owner's
  personal approval before merging MA-44.
