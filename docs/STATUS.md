# Status (updated Dec 2, 2026)

Staging: https://ledgerhub-staging.onrender.com (Render free + Neon free), see docs/ops/RUNBOOK-DEPLOY.md. Live checks done Dec 2: /health ok with DB, AR/RTL switch, login 401 for bad credentials, login rate limit 429. NOT yet live-verified: successful login, 403 on Admin/Ping, audit rows, lockout (need the demo admin login check, pending one vault approval).

Legend: done = implemented, tested, deployed. Docs-only counts only for documentation stories.

| Sprint | Stories | State |
|---|---|---|
| S0 | LH-004 docs and templates | done (docs committed) |
| S0 | LH-001 scaffold and CI | in progress (Dec 2): 4-layer solution, architecture tests pass locally (T1, T2); CI workflow live in .github/workflows, T3 and live deploy pending |
| S0 | LH-002 i18n shell | in progress (Dec 2): AR RTL / EN switch, resource-only layout tests pass; per-user persistence waits for login (S1), cookie for now; not deployed |
| S0 | LH-003 databases | in progress (Dec 2): InitialCreate migration, migrate-from-zero and TenantId reflection tests pass on Postgres 16; separate staging DB not created, not deployed |
| S1 | LH-010 tenant isolation (RLS) | in progress (Dec 2): T1, T2, T3 + policy coverage test pass; not deployed |
| S1 | LH-011 authentication | in progress (Dec 2): lockout (T1), TOTP incl. RFC 6238 vector (T2), login rate limit 429 (T3) pass; not deployed |
| S1 | LH-012 roles and page permissions | in progress (Dec 2): 403 for missing permission, denial audited (T1, T2) via web test; no admin UI for editing roles yet; not deployed |
| S1 | LH-013 platform admin | in progress (Dec 2): create company seeds roles, chart, approval defaults (T1); suspend blocks login (T2); audited (T3); no hard delete; service level only, no UI; not deployed |
| S1 | LH-014 plans and quotas | in progress (Dec 2): band limit blocks and plan change lifts (T1, T2) at service level; employees do not exist until S4, so the hook is not wired to a screen; not deployed |
| S1 | LH-015 audit log | in progress (Dec 2): before/after on update (T1), append-only for app role (T2); not deployed |
| S2 to S9 | all other stories | not started, stories written |

Open decisions for the owner: band thresholds and prices, bundle discount, trial length, payment channel timing, repo token renewal (token expires Jan 1, 2027).
Priority: PeopleHub closes first, LedgerHub runs in parallel.
