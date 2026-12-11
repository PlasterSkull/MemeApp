# Private metadata contract checks

The contract project was moved here in MA-33 because no retained application
project consumes it. These checks do not validate application behavior.

From the repository root, run:

```powershell
dotnet run --project test-impl/private-metadata-contracts/MemeApp.PrivateMetadata.Contracts.Tests
dotnet run --project test-impl/private-metadata-contracts/MemeApp.PrivateMetadata.Contracts.Boundary.Tests
```

The first executable tests synthetic contract behavior via linked source; the
second checks the actual assembly's visibility boundary. See the boundary
test's README for the important limits of these isolated checks.
