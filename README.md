# LedgerHub (working name)

Bilingual (Arabic RTL / English) multi-tenant SaaS ERP for Egyptian SMEs. Proposed wedge (not yet confirmed by the owner): workforce-to-ledger, meaning HR, attendance and payroll that post labour cost to the ledger, cost centres and jobs.

Stack and rules mirror PeopleHub: ASP.NET Core Clean Architecture, PostgreSQL with row-level security, free infrastructure only, stories and test cases before code, done means implemented, tested and deployed.

Docs: docs/STATUS.md (current state), docs/BACKLOG.md, docs/BLUEPRINT.md, docs/adr/, docs/stories/, docs/DOCUMENTATION-PLAN.md, docs/MARKET-AND-PLAN.md, docs/GO-TO-MARKET.md.
Admin guide: docs/admin/PLATFORM-ADMIN.md. ADRs: docs/adr/.

Production: https://ledgerhub-prod.onrender.com (Render free + Neon free, separate project and service; no demo data). Staging: https://ledgerhub-staging.onrender.com.

Status: Sprints 6 to 13 are done and live on staging, and Sprint 14 (the expansion work) has started with the counter sale at /Pos (LH-149) done and live. Sprints 0 and 1 hold a few open items (CI deploy job, the PeopleHub side of the contract suite). See docs/STATUS.md for the evidence row per story.

A new company starts at /Signup: company profile, plan, first sign-in and optional opening balances, which post as the opening journal from the standard chart template.

## Run and test
See docs/ops/RUNBOOK-LOCAL.md. Short version: `dotnet test` (needs Postgres, see runbook), then `LEDGERHUB_MIGRATE=1 dotnet run --project src/LedgerHub.Web`.

## Layout
src/LedgerHub.Domain, .Application, .Infrastructure, .Web (dependencies point inward, enforced by tests/LedgerHub.Tests/ArchitectureTests.cs). Sprint status: docs/STATUS.md.

## Local test database

The tests that use a plain `WebApplicationFactory<Program>` (localization, security review) run against the app's default connection string, so a local `ledgerhub_dev` database must exist on port 5433 (`createdb -E UTF8 -T template0 ledgerhub_dev`). Since LH-147 the data protection key ring is created in that database on first use, so without it those pages answer 500 in the test host. The other tests create their own throwaway database per run.
