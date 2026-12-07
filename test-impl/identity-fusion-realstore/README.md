# Identity/Fusion isolated real-store experiment

This is a test-only fixture, not application authentication or completion of
MA-15 task 1.1. It exercises synthetic Identity and Fusion writes against
an ephemeral PostgreSQL container, including explicit rollback and a
duplicate-identity race. It does not establish behavior on process death,
unknown commit outcome, security, or production operation scope.

On Windows, run `powershell -NoProfile -ExecutionPolicy Bypass -File
test-impl/identity-fusion-realstore/run-staged.ps1` from this checkout.
Docker and the two digest-pinned images in `run.ps1` are required; NuGet
restore needs network access. No host dotnet or host certificate store is used.
The wrapper stages only the original manifest inputs in a new directory under
`C:\Users\IvN\AppData\Local\Temp\opencode` and leaves that directory for
inspection. It verifies every input byte against the original manifest before
starting the original runner. Checkout newline differences are accepted only
if conversion reconstructs the exact original hash. The runner builds in a
container with locked restore, disconnects the build network, checks its
isolated test network and endpoint, and cleans up only its own Docker IDs.
As with the original runner, abrupt termination can prevent cleanup; inspect
the reported IDs. The generated synthetic password is visible to the Docker
daemon and process arguments and is not a real credential.

The original input manifest SHA-256 is
`4F345B55DD3A82650497926AD582A15AB4DC615D9A6AF990BAEBE3A2F8215835`;
the original final manifest SHA-256 is
`5445EC5335B9EA7A82BED805864E1A51CC075F5B7185A022D0705F7CA3860144`.
The original runner, test program, modified test project, three lockfiles,
NuGet configuration and input manifest are copied byte-for-byte. The test
project copy is necessary: it changes the production project into an
executable and adds Identity dependencies only in the isolated staging tree.
The fixture's UsersDbContext is also included: its mixed line endings cannot
be reconstructed from the checkout by uniform newline conversion, even
though its textual diff is empty. This one duplicate preserves the exact
tested bytes. Other production inputs are taken from the checkout and verified
against the manifest rather than duplicated. Historical logs and evidence are omitted.

Base commit `45970c45a229ad6890b5d514479e16a39de5f269` and remote integration
commit `e5ff19361e7fa5dd53c1d106c8333adc04811963` have the same tree
`2b5921c8c8defa4ccf877db28f7562bac64bdba4`, but are different commits.
An independent earlier rerun recorded stdout SHA-256
`2E5078C126212E6FFACD35C6DB916561FF6B9A69591DD43701D3220BBF2B2C6B`
and evidence SHA-256
`283801C198BE0359312675923D39796BE1DE208BCD8A34660388C3B44CD1C15E`;
its shell process exit was not captured, so it is not a full process PASS.

The staged version was subsequently run with all 45 original input hashes
verified, locked restore and experiment exit 0, runner process exit 0 and
wrapper process exit 0. Container inspection reported an internal test
network without host bindings, and cleanup reported its own container and
network IDs absent. This single run does not strengthen the scope above.

The workspace's Orca metadata and task lineage were checked, but no separate
worktree-create receipt was available. Before any PR, independently check
ancestry, the diff against the current remote integration, and its fresh base.
`git diff --check` reports CRLF/mixed-ending whitespace in the deliberately
byte-preserved input manifest and fixture files; changing them would invalidate
the recorded hashes.
