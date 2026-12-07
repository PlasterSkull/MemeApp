# Tag outbox V2 smoke

Run `dotnet run --project test-impl/library-tags/MemeApp.TagOutboxV2.Smoke`.
This executable uses synthetic data and temporary SQLite databases to exercise
local tag outbox and replica behavior. It does not test the UI or a complete
offline synchronization deployment.
