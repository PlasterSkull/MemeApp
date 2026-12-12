# Proposal

## Why

[MA-41](https://github.com/PlasterSkull/MemeApp/issues/41) replaces an unwired, MinIO-specific SDK registration with the same S3 signing contract backed by local SeaweedFS or an externally managed endpoint.

## What Changes

- Model local storage in Aspire, with a persistent data volume and development credentials outside source control.
- **BREAKING (configuration only):** replace `MediaStorage` endpoint and credential fields with a Toolkit connection string. Keep bucket configuration and the `IMediaStorage` and `StorageKey` contracts.
- Separate dev bucket preparation from normal application startup; production consumes, but never provisions, storage.

## Capabilities

### New Capabilities
- `infrastructure/object-storage`: storage connection, bucket readiness and URL signing.

### Modified Capabilities
None.

## Impact

Infrastructure category. Changes are limited to SystemHost, ServerHost composition, MediaStorage implementation, dependencies, verification and documentation. No domain code, API, client workflow, existing resource migration or deployment. Reconcile MA-40's shared host and package files before merge.
