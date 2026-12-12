# Media storage

`MemeApp.Infrastructure.MediaStorage.Contracts` owns `IMediaStorage` and `StorageKey`.
`S3MediaStorage` generates path-style SigV4 URLs locally: GET uses the caller's expiry;
PUT expires after 15 minutes and requires the signed `Content-Type`. No API route or
data-transfer workflow is part of this infrastructure. Treat URLs as bearer secrets.

## Connection and signing endpoint

In a Development Aspire run, SystemHost references `seaweedfs` from ServerHost.
`WithS3()` also enables Filer; `WithDataVolume()` retains `/data` between runs.
The Toolkit supplies development credential parameters (generated secret) and a
connection string with `Endpoint`, `AccessKey`, `SecretKey` and `FilerEndpoint`.
No Filer client is registered. Keep Master, Volume and Filer on trusted local
networks; S3 credentials do not protect the native APIs. Do not expose them
through public ingress or a tunnel.

Outside local development, provide an **existing bucket** and set
`ConnectionStrings__seaweedfs` via a server-side secret provider. Format only:

```text
Endpoint=https://objects.example.invalid;AccessKey=<access-key>;SecretKey=<secret-key>
```

Replace the old `MediaStorage:Endpoint`, `AccessKey` and `SecretKey` settings
with that connection string. Move any custom bucket/region from `MediaStorage` to
`MediaStorageSettings:Bucket` (default `memes`) and `MediaStorageSettings:SigningRegion`
(default `us-east-1`). `MediaStorageModule` binds these options in the infrastructure
assembly; the connection string remains Toolkit-owned. The origin must have no path prefix,
query, fragment or embedded credentials. HTTPS is required outside Development.
The configured scheme selects Toolkit `UseSsl` and the presigner protocol.
Configure DNS and any reverse proxy to preserve the **same origin** used for
signing, including the port. Never substitute the hostname in an issued URL.
An emulator or remote device may not reach workstation loopback; configure a
reachable S3 origin before signing for such clients.

Normal standalone ServerHost without this connection and synthetic registration
mode do not register storage. With the connection configured, the host uses
Toolkit `AddSeaweedFSS3Client("seaweedfs")`. For this default connection name,
the adapter can inject `IAmazonS3` directly: it resolves to the same singleton. Supply credentials scoped to
the operations/keys required, not bucket or account administration. ServerHost
does not create buckets, modify policies, migrate files or change credentials.

## Development bucket preparation (separate operator step)

Do not run this as part of application startup, publish, or production. Obtain
approval for the **specific local resource and bucket** first. No command in
this procedure should delete or replace data.

1. Verify the selected Aspire development instance, its allocated **S3** URL
   (not Master/Filer), the configured bucket and development identity. Use
   only that endpoint/identity for every subsequent request.
2. Wait for Master capacity (`WaitFor`), then issue signed `HeadBucket` against
   the bucket. Retry transient network/5xx failures on a bounded schedule
   (e.g. 10 attempts two seconds apart); timeout means not ready, not missing.
3. If HEAD succeeds, finish. Stop on access denial, redirects, signature errors
   or an ambiguous response. Only an authoritative missing-bucket response
   from the verified gateway warrants `CreateBucket` for this exact name.
4. Require a successful final `HeadBucket`, including after a concurrent
   create reporting that the bucket is already owned by this identity.
   Propagate other errors; never empty an existing bucket, change ACLs or
   recreate volumes to make a probe pass.

Master health checks topology capacity; they do not prove S3 or bucket readiness.
The Toolkit client's default `ListBuckets` probe is disabled: it requires
account-wide permissions and still does not establish access to a specific bucket.
For production, provision/verify the bucket separately under operator control.

Offline regression check (no host or network storage started):
`dotnet run --project test-impl/media-storage --no-launch-profile`.
For API details see the [Aspire hosting](https://aspire.dev/integrations/databases/seaweedfs/seaweedfs-host/)
and [client](https://aspire.dev/integrations/databases/seaweedfs/seaweedfs-connect/) references.
