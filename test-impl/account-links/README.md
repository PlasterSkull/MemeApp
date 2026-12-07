# Account link parsing smoke test

This non-UI smoke test checks the mobile account link parser using synthetic
inputs. It does not navigate to the links or contact a server.

From the repository root, run:

```powershell
dotnet run --project test-impl/account-links/MemeApp.AccountLink.Smoke.csproj
```

The project links the production `AccountLink.cs` source; it does not require
the mobile workload.
