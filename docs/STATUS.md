# Status (updated Dec 2, 2026)

Legend: done = implemented, tested, deployed. Docs-only counts only for documentation stories.

| Sprint | Stories | State |
|---|---|---|
| S0 | LH-004 docs and templates | done (docs committed) |
| S0 | LH-001 scaffold and CI | in progress (Dec 2): 4-layer solution, architecture tests pass locally (T1, T2); CI workflow live in .github/workflows, T3 and live deploy pending |
| S0 | LH-002 i18n shell | in progress (Dec 2): AR RTL / EN switch, resource-only layout tests pass; per-user persistence waits for login (S1), cookie for now; not deployed |
| S0 | LH-003 databases | in progress (Dec 2): InitialCreate migration, migrate-from-zero and TenantId reflection tests pass on Postgres 16; separate staging DB not created, not deployed |
| S1 | LH-010 tenant isolation (RLS) | in progress (Dec 2): migration, non-owner role ledgerhub_app, per-connection tenant interceptor; T1, T2, T3 and policy-coverage test pass locally; not deployed |
| S1 | LH-011 to LH-015 | not started |
| S2 to S9 | all other stories | not started, stories written |

Open decisions for the owner: band thresholds and prices, bundle discount, trial length, payment channel timing, repo token renewal (token expires Jan 1, 2027).
Priority: PeopleHub closes first, LedgerHub runs in parallel.
