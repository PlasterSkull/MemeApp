# Synthetic EF/Npgsql shared-transaction spike

This is a standalone experiment, not product code. Two unrelated synthetic subjects,
Alpha and Beta, have separate EF Core contexts and PostgreSQL tables. Both contexts
use the **same open NpgsqlConnection**; Alpha begins a transaction and Beta explicitly
enlists using `UseTransactionAsync` with the underlying transaction. Each context
saves its own row. An independent, fresh physical connection checks committed state.
The commit produces (1,1); explicit rollback produces (0,0). In the negative control,
Beta uses a separate connection without enlistment and commits independently: after
Alpha rolls back the independent observer sees (0,1). This guards against a test
that would pass without actual enlistment.

This confirms only this small EF Core/Npgsql/PostgreSQL configuration and these
scenarios. It does not establish Fusion identity, actual application context
lifetime/transaction wiring, deployed versions or topology, concurrency, retries,
failures during commit, production security, admission, authorization, or endpoints.
It is not a distributed transaction.

## Reproduce

From the clone root on Windows with Docker Linux containers running and NuGet access:

```powershell
docker pull postgres:16.11
docker pull mcr.microsoft.com/dotnet/runtime:10.0.15
powershell -NoProfile -ExecutionPolicy Bypass -File ./test-impl/ef-shared-transaction/run.ps1
```

The script uses the digests below, not mutable tags, publishes the net10.0 app locally
with locked NuGet dependencies, creates a unique internal Docker network and two
uniquely named containers, copies only published synthetic binaries into the runner,
checks readiness, runs the test, and removes only those container/network IDs in
`finally`. No host ports, bind mounts, Docker socket, personal files or persistent
volumes are supplied. Database data and the runtime temp directory use tmpfs;
the runner's writable container layer is disposable. Each container has 512 MiB,
one CPU and 128 PID limits. Images are retained. The local publish directory is
removed; normal ignored `bin`/`obj` build artifacts remain.

The random short-lived database password is passed via container environment and
Docker create command arguments, not printed deliberately; a sufficiently privileged
local user or Docker daemon operator can inspect it while running. This is isolation
for disposable testing, not protection from the host or Docker administrator.
Container termination, daemon crash, or loss of the PowerShell process can bypass
`finally`; in that event inspect names starting `ma15-spike-` and remove **only IDs
confirmed to belong to that run**. Review cleanup warnings. Never run global prune.

## Provenance and observed result

Base `3a6f7c62f998365bf78be8f09b25f7c3c503f874`, independent
`MA-15-proposal-clean` clone, 2026-12-07. Docker server 28.3.2;
host .NET SDK 11.0.100 built the net10.0 target; container runtime 10.0.15.
Npgsql.EntityFrameworkCore.PostgreSQL 10.0.0, Npgsql 10.0.0 and EF Core 10.0.0;
complete transitive versions and NuGet content hashes are in `packages.lock.json`.

Official Docker Hub `postgres:16.11` resolved locally to
`postgres@sha256:468e1f126ca5af849799cda06ac9b03d8090aae9fa5163408b3e8da44fad0702`.
Official Microsoft Container Registry `mcr.microsoft.com/dotnet/runtime:10.0.15`
was pulled and resolved to
`mcr.microsoft.com/dotnet/runtime@sha256:116e9caba2b281671b9157a5ca8d1171ec0868b5cd00272500ab13a6dc384a48`.

Final command exited 0 and printed:

```text
PASS commit: alpha=1, beta=1
PASS rollback: alpha=0, beta=0
PASS negative control: alpha=0, beta=1
PASS: committed both, rolled back both, and detected the unenlisted write.
```

The runtime also printed `Cannot load library libgssapi_krb5.so.2`; password-based
PostgreSQL connections succeeded, but Kerberos/GSSAPI was not tested. No scenarios
were skipped. Earlier attempts exposed and fixed: PowerShell execution policy,
central package version management inheritance, Docker copying into read-only rootfs,
invalid `dotnet publish --locked-mode` switch, and Docker copy into a tmpfs obscured
by its mount. After final run, `docker ps -a --filter name=ma15-spike-` and
`docker network ls --filter name=ma15-spike-` returned no matching resources.

SHA-256 of experiment inputs (README excluded to avoid self-reference):

```text
6759c274b2178b888930c85382f0c6f0eec4f66225b870b14f914ef65160bc48  Program.cs
643ed999c5100c4727ee020de6d94a5c883903b94f2aabb0fb6f7c53e971c168  Spike.csproj
e7d2da627c0c4ff2d640f52beacb66bc617ea5532912c5d68c21138e426e9f64  run.ps1
c67659586cf605e4f21668712c8d6818a77292bfd51e7970e302f003d340dc11  packages.lock.json
```
