# Object storage

## Purpose

Provide a single server-side signing contract for configured S3-compatible storage, independent of how its infrastructure is provisioned.

## ADDED Requirements

### Requirement: Environment-specific storage
Local Aspire development SHALL supply the S3 gateway connection to ServerHost. Production SHALL use externally managed storage without creating containers, buckets or policies.

#### Scenario: External storage
- **WHEN** ServerHost receives external storage configuration
- **THEN** it signs against that endpoint and configured bucket without provisioning storage.

### Requirement: Development bucket preparation
Development bucket preparation SHALL be a separate, explicitly authorized operation, recognize an existing bucket, and distinguish a missing bucket from access denial or an unavailable gateway.

#### Scenario: Repeated preparation
- **WHEN** the configured development bucket already exists and is accessible
- **THEN** preparation succeeds without replacing it or changing its contents or permissions.

### Requirement: Signed storage URLs
The storage adapter SHALL sign the client-reachable endpoint without changing the signed host, using GET with caller-provided expiry and PUT with the requested content type and a fifteen-minute expiry.

#### Scenario: Client uses signed URL
- **WHEN** a caller requests an upload URL
- **THEN** the adapter returns a URL for that key and bucket bound to PUT and the supplied content type.
