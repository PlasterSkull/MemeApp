# Private metadata model and storage checks

From the repository root:

```powershell
dotnet run --project test-impl/private-metadata/MemeApp.PrivateMetadata.AdmissionModel.Tests
dotnet run --project test-impl/private-metadata/MemeApp.PrivateMetadata.Storage.Tests
```

The admission model is synthetic and does not verify a production security
boundary; see its README. The storage check uses a synthetic SQLite database
in a newly created directory under the process temporary directory and retains
that directory for inspection. Neither check uses real user data.
