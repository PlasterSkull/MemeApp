# Design

## Context

The existing adapter builds an unkeyed SDK v3 client from `MediaStorage` settings. Neither local Aspire nor ServerHost wires that module. NuGet lists stable Hosting and Client 17.0.0; the Client nuspec requires AWSSDK.S3 >= 4.1.2.

## Goals / Non-Goals

Keep signing local and preserve the existing public contract. Do not introduce storage routes, Filer consumers, domain changes, automatic migrations or production admin operations.

## Decisions

- Register storage in `MediaStorageModule : ConfigurationModule`. Bind `MediaStorageSettings`
  from its namesake section; the Toolkit consumes the separate secret connection string.
  Keep the offline signing fixture under `test-impl/media-storage`, not the test suite.

- Use `AddSeaweedFS("seaweedfs").WithS3().WithDataVolume()` for local development. `WithS3` also starts Filer. Reference the resource from ServerHost, not native clients. Do not expose the Master, Volume or Filer publicly.
- Use `AddSeaweedFSS3Client("seaweedfs")` on the host builder. The Toolkit registers a keyed singleton and, for this name, its unkeyed alias. Inject that client rather than registering another SDK factory. Prefer the SDK v4 dependency over maintaining v3 compatibility.
- Use `ConnectionStrings:seaweedfs` for external endpoint and signing credentials from secret configuration. Require TLS for external production use, path-style access, and a hostname reachable by the server and intended clients. Never rewrite a signed URL. Configure client and presigner protocol consistently for local HTTP.
- Document a separate opt-in, development-only bucket preparation procedure: verify the exact local endpoint and bucket, wait with bounded retries for S3, HEAD the bucket, create only on confirmed absence, recheck after a concurrent create, propagate access errors and verify final HEAD. No blanket create on failure, bucket removal or production bootstrap.

## Risks / Trade-offs

The hosting health check verifies Master capacity; Toolkit S3 health lists buckets and does not verify the selected bucket. Production should not require account-wide list access for signing. Emulator/device loopback is not the developer workstation. Presigned URLs are bearer credentials: do not log them. Persistent local volumes are not a backup or a migration path for existing data.
