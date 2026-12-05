# Run LedgerHub locally

Needs .NET 8 SDK and PostgreSQL 16.

1. Start PostgreSQL. Default dev connection: `Host=localhost;Port=5433;Username=postgres;Database=ledgerhub_dev`. Override with env `LEDGERHUB_DB`.
2. Create or update the schema: `LEDGERHUB_MIGRATE=1 dotnet run --project src/LedgerHub.Web` (applies migrations at start), or `dotnet ef database update -p src/LedgerHub.Infrastructure -s src/LedgerHub.Web`.
3. Open the printed URL. `/health` returns app and DB state. Use the language buttons for Arabic (RTL) or English.
4. Tests: `dotnet test`. Integration tests create throw-away databases on the server in env `LEDGERHUB_TEST_PG` (default `Host=localhost;Port=5433;Username=postgres;Database=postgres`).

New migration: `dotnet ef migrations add <Name> -p src/LedgerHub.Infrastructure -s src/LedgerHub.Web`.

Deploy (Render + Neon, free tier): not set up yet, planned at the end of Sprint 0.

If `dotnet test` seems to hang with no output, run `dotnet build-server shutdown` first: the MSBuild and Razor build servers can hold a test run open after an interrupted one.
