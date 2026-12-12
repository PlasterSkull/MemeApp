# Object Storage Specification

## Purpose

Provide a single server-side signing contract for configured S3-compatible storage, independent of how its infrastructure is provisioned.

## Requirements

### Requirement: Environment-specific storage
Local Aspire development SHALL supply the S3 gateway connection to ServerHost. Production SHALL use externally managed storage without creating containers, buckets or policies.

#### Scenario: External storage
- **WHEN** ServerHost receives external storage configuration
- **THEN** it signs against that endpoint and configured bucket without provisioning storage.

#### Scenario: Unsafe production connection
- **WHEN** an external production connection specifies a non-HTTPS origin or lacks signing credentials
- **THEN** storage registration fails instead of silently using HTTP or anonymous signing.

### Requirement: Development bucket preparation
Development bucket preparation SHALL be a separate, explicitly authorized operation, recognize an existing bucket, and distinguish a missing bucket from access denial or an unavailable gateway.

#### Scenario: Repeated preparation
- **WHEN** the configured development bucket already exists and is accessible
- **THEN** preparation succeeds without replacing it or changing its contents or permissions.

#### Scenario: Gateway or permission error
- **WHEN** the separate development preparation procedure cannot establish that the bucket is missing
- **THEN** it does not create or replace a bucket, even if the Master reports storage capacity.

### Requirement: Signed storage URLs
The storage adapter SHALL sign the client-reachable endpoint without changing the signed host, using GET with caller-provided expiry and PUT with the requested content type and a fifteen-minute expiry.

#### Scenario: Client uses signed URL
- **WHEN** a caller requests an upload URL
- **THEN** the adapter returns a URL for that key and bucket bound to PUT and the supplied content type.

#### Scenario: Signed download
- **WHEN** a caller requests a download URL with a specific expiry
- **THEN** the adapter signs GET for that key at the configured origin using the requested lifetime.
