# Account mail checks

From the repository root, run:

```powershell
dotnet run --project test-impl/account-mail/MemeApp.AccountMail.Smoke
dotnet run --project test-impl/account-mail/MemeApp.AccountMail.Queue.Smoke
```

The sender check uses an in-memory HTTP handler; the queue check uses a temporary
SQLite database, temporary data-protection keys, and a fake sender. Neither
requires real accounts or an email provider. See the sender's README for its
configuration and deployment limitations.
