# Tasks

## 1. S3 adapter

- [x] 1.1 Replace provider-specific settings and signing classes with the SDK v4 adapter. Verify GET expiry, PUT expiry and signed content type with offline signing tests; leave contract files unchanged.

## 2. Host composition

- [x] 2.1 Reference the Toolkit 17.0.0 packages, model development SeaweedFS and wire ServerHost to the Toolkit client's singleton. Verify host projects compile and external configuration does not provision resources.
- [x] 2.2 Document configuration migration, endpoint visibility, secret handling, health limitations and the idempotent development bucket procedure; check documented keys against registrations.

## 3. Integration checks

- [x] 3.1 Validate the OpenSpec change strictly, verify the diff excludes domain code and report any untested live behavior and MA-40 overlaps.
