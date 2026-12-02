# LedgerHub (working name)

Bilingual (Arabic RTL / English) multi-tenant SaaS ERP for Egyptian SMEs. Proposed wedge (not yet confirmed by the owner): workforce-to-ledger, meaning HR, attendance and payroll that post labour cost to the ledger, cost centres and jobs.

Stack and rules mirror PeopleHub: ASP.NET Core Clean Architecture, PostgreSQL with row-level security, free infrastructure only, stories and test cases before code, done means implemented, tested and deployed.

Docs: docs/STATUS.md (current state), docs/BACKLOG.md, docs/BLUEPRINT.md, docs/adr/, docs/stories/, docs/DOCUMENTATION-PLAN.md, docs/MARKET-AND-PLAN.md, docs/GO-TO-MARKET.md.
Admin guide: docs/admin/PLATFORM-ADMIN.md. ADRs: docs/adr/.

Status: planning complete for all epics and sprints (S0 to S9); implementation not started. See docs/STATUS.md.

## Run and test
See docs/ops/RUNBOOK-LOCAL.md. Short version: `dotnet test` (needs Postgres, see runbook), then `LEDGERHUB_MIGRATE=1 dotnet run --project src/LedgerHub.Web`.

## Layout
src/LedgerHub.Domain, .Application, .Infrastructure, .Web (dependencies point inward, enforced by tests/LedgerHub.Tests/ArchitectureTests.cs). Sprint status: docs/STATUS.md.
