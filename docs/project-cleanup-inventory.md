# Project cleanup inventory (MA-33)

The local and production environments are intended to use the same target
`src` applications, configured for their respective external resources. This
cleanup does not implement the future server/client architecture, auth, or
library functionality. In particular, the retained ServerHost is not proven
to implement those features, and no new host has been created.

| Area | Assessment and action |
|---|---|
| Apps.NativeHost | Replaces Apps.Mobile as the Windows/Android MAUI platform host, retaining applicable platform resources and mounting the existing UI.Core router directly. Demo/offline pages and services were removed; the shared home is a placeholder, not a working library. |
| Demo.Contracts, Demo.Server | Only the mobile demo and demo tests consumed these. Removed the demo stack and its tests, rather than treating test coverage as product use. |
| Candidate.Server | A guarded disposable wrapper around Local.Services, used by its own smoke. Removed together with that smoke. |
| Local.Contracts, Local.Services, Local.Server, Local.AppHost | A separate disposable application stack, not environment-specific configuration of ServerHost. Removed it and its prototype-specific RPC, Aspire and UI checks. |
| Sync.Client, Experiments/Sync | Offline replication code used by the removed prototype mobile and local stack and their tests, not by the retained application. Removed rather than promoting it or moving a full application into `test-impl`. |
| Experiments/Accounts and AccountMail.Queue | Disposable identity and queue code consumed by the local prototype and its checks, not the existing Users domain. Removed; design research may consult [the prior tree](https://github.com/PlasterSkull/MemeApp/tree/c00948e/src/dotnet/Experiments/Accounts) without treating it as approved production auth. |
| Experiments/Library | SQLite prototype consumed by Local.Services and prototype checks, not by the retained domain host. Removed along with dependent checks; its prior source remains in Git history. |
| PrivateMetadata.Contracts | Independent contract/decoder hypothesis with no retained application consumer. Moved with its contract checks to `test-impl/private-metadata-contracts`; this does not establish a production boundary. |

Other removed tests exercised only the removed stack, not the production
implementation; they do not prove the retained application works. Checks of
the actual shared shell and mobile router live under `tests/`.
Remaining independent synthetic experiments are not production assurances.
Historical registration research is not a working authentication flow.

## Verification and limitations

- `dotnet build MemeApp.slnx`: passed, with existing NU1510 warnings.
- Windows and Android builds of `Apps.NativeHost`: passed; no device/UI runtime
  verification was performed.
- `tests/MemeApp.Mobile.Routing` checks the native XAML root and renders the real shared
  placeholder using synthetic Blazor infrastructure; it does not test a backend.
- The Users model check passed at the time of MA-33 using SQLite and Npgsql
  model inspection. The check was later removed in MA-40.
- The shared-shell HTTP check requires a
  separately owned loopback ServerHost; running it without the required URL
  fails its argument guard and the HTTP portion was not run.
- Both independent private-metadata contract checks passed after the move.
- Before deletion, `MemeApp.Sync.Smoke` failed at line 63 on unresolved V1
  operations during V2 activation. This baseline failure was not fixed and
  deleting the experiment is not a passing test result.
- SystemHost registers NativeHost's Windows and Android resources using
  preview `Aspire.Hosting.Maui`; no API reference, service discovery or tunnel
  is configured. AppHost resource launch, emulator, TLS and telemetry were not
  exercised. NativeHost is built separately from the workload-independent
  solution; the same NativeHost project is intended for all environments.
- Full local/production parity, functional accounts, library and sync, and
integration with external resources remain future work subject to the
separate architecture decision. The old prototype behavior was deliberately
removed, not silently migrated.

At the time of MA-33, the gallery-filter and browser-registration proposals
both took the experimental code as their starting point. MA-40 later removed
the browser-registration proposal and its synthetic flow. The current server
account contract is [server/account-sign-in](../openspec/specs/server/account-sign-in/spec.md).

Historical descriptions of the removed stack in
[`draft-status.md`](https://github.com/PlasterSkull/MemeApp/blob/6b66fb92fc5a88b993b8d5a0465d6cf381b9eb5e/docs/draft-status.md),
[`mvp-components.md`](https://github.com/PlasterSkull/MemeApp/blob/6b66fb92fc5a88b993b8d5a0465d6cf381b9eb5e/docs/mvp-components.md),
and .NET migration evidence are snapshots of the old
state, not runnable instructions for the current tree.
