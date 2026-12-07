# Synthetic admission model

Run `dotnet run --project test-impl/private-metadata/MemeApp.PrivateMetadata.AdmissionModel.Tests`.
This standalone executable uses only in-memory synthetic data and no project
references, network, real credentials or services. It models assumed admission
and revoke ordering, not a production boundary, verifier, cache, or store.
Passing tests do not establish authentication safety, actual linearizability,
cross-node behavior or readiness for exposure. OpenSpec task 1.2 remains open:
the real trusted verifier and its ordering remain unimplemented and unverified.
