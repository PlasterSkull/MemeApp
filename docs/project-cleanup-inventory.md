# Project cleanup inventory (MA-29)

Compared with `dbacee502df842dde73001d8cb6d44766e0fb9a4`, the baseline
contains the four `Apps` host/UI projects, the Memes and Users contracts/core
pairs, the two MediaStorage projects, and Common. These eleven remain. The
following additional projects are not automatically redundant merely because
the original solution omitted them:

| Projects | Purpose and dependency assessment | Decision |
|---|---|---|
| Apps.Mobile | MAUI/Blazor client, uses UI.Core, Demo.Contracts, and Sync.Client | Retain; separate workload-specific build |
| Demo.Contracts, Demo.Server | Demo API and loopback server; consumed by Mobile and demo smoke tests | Retain as a demo, not a production service |
| Local.Contracts, Local.Services, Local.Server, Local.AppHost | Disposable RPC contract, implementation, server and Aspire launcher; used by local/RPC smoke tests | Retain as experimental hosts |
| Candidate.Server | Explicitly guarded disposable candidate host using Local.Services, exercised by candidate smoke tests | Retain, not production-ready |
| Sync.Client | Client-side replication, used by Mobile and RPC tests; depends on Local.Contracts and Sync | Retain |
| Accounts.Prototype (formerly Shared/MemeApp.Accounts) | Identity/mail prototype consumed by Local.Services, mail queue, and account tests; **not** the Users production boundary | Retain under Experiments/Accounts; preserve assembly identity |
| AccountMail.Queue | SQLite mail queue depending on the Accounts prototype and exercised by queue tests | Retain under Experiments/Accounts |
| Library.Server | SQLite library prototype consumed by Local.Services and library/replication tests; depends on Sync | Retain under Experiments/Library |
| PrivateMetadata.Contracts | Experimental contracts with direct contract and assembly-boundary checks | Retain under Experiments/PrivateMetadata |
| Sync | Offline store, journal and replication models consumed by Library.Server, Sync.Client and tests | Retain under Experiments/Sync |

`Shared` is intended for domain-independent utilities, so these feature-specific
prototypes were moved out rather than promoted into production domains.
Existing namespaces and assembly names remain stable, and the five relocated
libraries are included in the solution. Other existing experimental hosts
remain separately buildable; in particular this change does not add a MAUI
workload requirement to the solution.

## test-impl assessment

These are purpose-specific executable checks or reproducible fixtures, not
projects to delete solely for being outside the solution. They are retained:

| Area | Value retained |
|---|---|
| account-links | Parses mobile confirmation/reset links using synthetic input |
| account-mail (two projects) | Separately exercises mail sender and durable queue |
| ef-shared-transaction | Synthetic PostgreSQL transaction experiment with negative control |
| identity-fusion-realstore | Hash-pinned isolated Identity/Fusion fixture; its duplicated project and context are intentional inputs, not a second application project |
| import-journal | Exercises import persistence and failure handling |
| library-tags (two projects) | Tests server tag updates and client outbox/reconciliation |
| mobile-routing | MAUI-specific routing and UI checks |
| private-metadata (two projects) | Synthetic admission model and SQLite storage tests; the model is not production authentication |
| private-metadata-contracts (two projects) | Contract decoding and independent assembly-boundary checks |
| shared-shell | Shared Blazor shell and route checks |
| users-model | Users EF model check |

`account-registration` also contains scripts and evidence but no project.
No assessed project was removed: each has a distinct identifiable role or
consumer. This is not a claim that prototypes are production-ready, that all
their scenarios passed, or that the remaining structure is the future skeleton.
The cleanup does not implement new behavior or migrate frameworks.
