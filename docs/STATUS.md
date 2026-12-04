# Status (updated Dec 3, 2026)

Staging: https://ledgerhub-staging.onrender.com (Render free + Neon free), see docs/ops/RUNBOOK-DEPLOY.md. Live checks done Dec 2: /health ok with DB, AR/RTL switch, login 401 for bad credentials, login rate limit 429. Staging runs commit e2033e8 (Sprints 2 to 4, migrations applied). Live Dec 3: /health ok, POST /api/v1/pair with a bad code gives 400, POST /api/v1/webhooks without credentials gives 401. Also live-verified Dec 2 with the demo admin (vault-approved): login 200, /Admin/Ping 200 signed in, logout, then 401. Neon DB password rotated and /health re-checked ok. NOT yet live-verified: 403 for a role without the permission, audit rows on staging, lockout (these pass in the automated tests against Postgres 16).

UI slice 1 (Dec 3, tested, deploy pending): Approvals inbox with approve/reject, Trial balance with CSV export, Failed jobs page. AR/EN, RTL, permission-gated. Everything else is still service level.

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
| S1 | LH-015 audit log | **Done (Dec 4)**: events with user, tenant, time and append-only (tests); /Audit screen live on staging. Evidence: qa admin sees 6 permission.denied rows from the earlier viewer 403s, viewer gets 403 on /Audit. |
| S2 | LH-020 org and cost centres | implemented and tested (Dec 3): T1, T2, T3 pass; service level, no UI yet; deploy pending |
| S2 | LH-021 chart of accounts | implemented and tested (Dec 3): seed count, group accounts block posting, uniqueness; service level, no UI yet |
| S2 | LH-022 items and tax | implemented and tested (Dec 3): unit conversion, invalid factor, dated tax rates; no UI yet |
| S2 | LH-023 parties | implemented and tested (Dec 3): tax ID validation, duplicate warning, credit limit; no UI yet |
| S2 | LH-026 currencies | implemented and tested (Dec 3): dated rates, missing rate blocks with a clear message; no UI yet |
| S2 | LH-024 approval chains | implemented and tested (Dec 3): threshold routing, self-approval blocked, parallel and multi-step, reject with reason, audit rows; inbox UI live (empty on staging); request creation and chain setup screens still missing, so not Done |
| S2 | LH-027 delegation, reminders | implemented and tested (Dec 3): delegate inbox in date range, reminder at 24 and escalation at 48 business hours (Fri and Sat excluded, configurable); not yet run from the job queue |
| S2 | LH-028 segregation of duties | implemented and tested (Dec 3): rule on blocks, rule off allows; no UI yet |
| S2 | LH-025 job queue | **Done (Dec 3)**: retry with backoff, dead-letter, correlation ID (tests); jobs page live on staging, signed in as demo admin, shows 'No failed jobs'. Worker runs in-process on staging. |
| S3 | LH-030 journals and posting | implemented and tested (Dec 3): unbalanced rejected, posted journals append-only at DB level (app role has no UPDATE/DELETE), reversal mirrors, group/inactive accounts rejected; service level, no UI |
| S3 | LH-031 fiscal periods | implemented and tested (Dec 3): closed period blocks posting, reopen needs periods.reopen and is audited with reason; no UI |
| S3 | LH-032 sales invoice with VAT | implemented and tested (Dec 3): decimal rounding away from zero per line, mixed rates, posts AR/revenue/VAT, approval over threshold holds posting, credit note reverses, foreign currency stores rate; no UI |
| S3 | LH-035 customer receipts | implemented and tested (Dec 3): partial, over-payment kept as unallocated credit, unallocate; no UI |
| S3 | LH-033 supplier bill | implemented and tested (Dec 3): posts AP, expense, input VAT, withholding deducted, duplicate invoice number warns; three-way match is "not applicable" until purchasing exists (S4+); no UI |
| S3 | LH-036 supplier payments and cheques | implemented and tested (Dec 3): Issued, Deposited, Cleared, Bounced with illegal transitions blocked, bounce reopens the bill; no UI |
| S3 | LH-037 bank reconciliation | implemented and tested (Dec 3): CSV import, auto-match (same amount, within 3 days), manual match, unmatched list, reconciled lines locked; no UI |
| S3 | LH-034 core reports | implemented and tested (Dec 3): trial balance, general ledger, ageing, income statement, balance sheet, cost centre filter; export is CSV only, native xlsx and PDF still open; trial balance screen + CSV live on staging (empty ledger); other reports, xlsx and PDF open, so not Done |
| S4 | LH-040 employees and contracts | implemented and tested (Dec 3): AES-GCM encrypted national ID and IBAN (T1), plan cap (T2), assignment history (T3); key in env LEDGERHUB_DATA_KEY; no UI |
| S4 | LH-041 attendance | implemented and tested (Dec 3): idempotent punch import, late/early/overtime flags, manual entry needs reason and a second approver; device times are local wall-clock; ZKTeco bridge itself not built (import API only); no UI |
| S4 | LH-042 leave | implemented and tested (Dec 3): ledger balances, insufficient blocked, carry-over, approval chain; no UI |
| S4 | LH-043 payroll run | implemented and tested (Dec 3): fixed-example net pay, frozen settings snapshot, approved run immutable, preparer cannot approve; rates are EXPERIMENTAL placeholders, not legally certified; no UI |
| S4 | LH-046 loans | implemented and tested (Dec 3): schedule, payroll deduction, early settlement; no UI |
| S4 | LH-130 pairing | implemented and tested (Dec 3): service and POST /api/v1/pair; wrong, reused, expired codes rejected, audited; PeopleHub side (pairing screen) not built here |
| S4 | LH-131 signed webhook receiver | implemented and tested (Dec 3): POST /api/v1/webhooks, HMAC, duplicate ignored, retry then dead-letter; worker runs jobs |
| S4 | LH-132 sync | implemented and tested (Dec 3): employee create/terminate as read-only records, cost centre round trip via signed outbox; PeopleHub publisher not built here |
| S4 | LH-136 integration admin | implemented and tested at service level (Dec 3): rotate key, status counts; no page yet |
| S5 to S9 | all other stories | not started, stories written |

Open decisions for the owner: band thresholds and prices, bundle discount, trial length, payment channel timing, repo token renewal (token expires Jan 1, 2027).
Priority: PeopleHub closes first, LedgerHub runs in parallel.

| S5 | LH-044 payroll to GL posting | **Done** (Dec 4 14:49, live on staging qa company): run prepared, self-approval blocked, approved by a second user, posted from the Payroll screen as one journal (5000, 2100, 2110 on the trial balance), replay returned the same journal with no duplicate, "Payroll 2026-12" listed in Journals. Bug found live and fixed: UpgradeCompanyAsync checked accounts across companies, so older companies missed 2110/2120/1300 (test added). Rates are EXPERIMENTAL placeholders. |
| S5 | LH-045 labour cost report | implemented and tested (Dec 4): per month and cost centre, gross + employer insurance, ties to the payroll journal, filter by cost centre. Project filter missing (employees have no project link yet), so not Done; UI live (labour screen, 9,500.00 for 2026-12 verified on staging) |
| S1 | LH-015 audit log | audit viewer screen /Audit added (Dec 4, tested, deploy pending): filter by action, admin only, viewer 403. Live check pending |
| S5 | LH-051 e-invoice builder and signing | implemented and tested (Dec 4): deterministic JSON, golden file, local RSA signature verifies, 5-decimal rounding. EXPERIMENTAL: layout is our reading of the public ETA SDK and is not validated on ETA preprod (needs a registered taxpayer); real signing needs the taxpayer certificate token. Not Done |
| S5 | LH-054 item coding GS1/EGS | implemented and tested (Dec 4): a line without a valid code blocks the build. No screen to enter codes yet. Not Done |
| S4/S5 | UI slice 2: /Employees, /Payroll, /Payroll/Labour | implemented and tested (Dec 4, 101 tests): add employee, prepare run, approve (preparer blocked), post to ledger, labour cost table, viewer 403. Live check pending deploy. Leave, attendance, loans and integration admin screens still missing |
| S4 | UI slice 3: /Integration (LH-136 screen) | implemented and tested (Dec 4, 104 tests): link status, new pairing code and key rotation shown once, UsersManage only, viewer 403. Live on staging Dec 4 16:03 (qa company): boss sees status, pairing code shown once, rotate on an unlinked company refused cleanly; viewer gets 403 on page and POST. Rotation against a real linked PeopleHub is not live-verified yet, so LH-136 stays not Done |
| S3 | UI slice 4: /Sales (sales invoice screen) | implemented and tested (Dec 4, 105 tests): add customer, create draft invoice with up to 3 lines and tax %, submit (approval chain applies), post approved, viewer read-only. Live on staging Dec 4 16:03: customer added, draft with 228.00 total (2 x 100 + 14%), submitted and posted (no approval chain configured), 1100/4000/2200 on the trial balance; viewer reads the page, POST 403. Receipts, credit notes and approval-chain path have no screen yet, so the invoice stories are not Done |
| S0 | LH-135 contract tests and schema versioning | LedgerHub side implemented and tested (Dec 4, 108 tests): docs/contracts/v1/events.json, samples validated, processor accepts every sample, breaking change detected (T1). Not Done: the AC needs the same suite in the PeopleHub repo CI, which is not in this build |
| S6 | LH-062 warehouses, stock moves, WAC | **Done** (Dec 4 18:36, live on staging qa company): two receipts (10 at 12.50, 10 at 17.50) gave average 15.0000, issue of 4 valued 240.00 on the stock report, issue of 999 refused ("Insufficient stock"), trial balance shows 1400, 2010 and 5200. T3 (report equals GL 1400) is covered by the automated test. Migration with RLS applied on staging. 113 tests |
| S6 | LH-066 transfers between warehouses | **Done** (Dec 4 19:25, live on staging qa company): ship put 3 units in transit (IN-TRANSIT row on the stock report), receive completed it into W2, a second receive was refused ("already received"). Cost travels with the goods, valuation still ties to GL. 116 tests |
| S6 | LH-064 stocktake | **Done** (Dec 4 20:19, live on staging qa company): sheet from system quantity, count of 5 entered by one user, self-approval refused, approved by a second user (qa admin), stock value moved from 240.00 to 120.00 (W1 5 x 15 plus W2 3 x 15), sheet closed, 1400 on the trial balance. Nothing posted before approval (automated T2). 118 tests |
| S6 | LH-065 batches and expiry | **Done** (Dec 4 21:07, live on staging qa company): two batches received, expiry alert listed the batch due in 5 days, FEFO issue consumed the soonest first, an issue larger than the unexpired stock was refused. 120 tests |
| S10 | LH-137 payroll.posted v1.1 contract and handler | **Done** (Dec 4 22:46, live on staging qa company through the real signed endpoint): tampered body refused 401, signed event accepted 202 and posted one journal (visible in Journals), duplicate delivery ignored, correction (calcVersion 2) reversed and reposted, no dead letters. 125 tests incl. T1-T3, T6, unknown component, forward-compatible fields; contract v1.1 in docs/contracts |
| S10 | LH-138 per-tenant payroll account mapping | **Done** (Dec 4 23:41, live on staging qa company at commit 3cc4ca8): /Integration/Mapping listed all ten components with their default accounts; the admin changed tax from 2120 Payroll tax payable to 2200 VAT payable and the page kept it after reload; the audit log shows payroll.map.update for entity PayrollMapping tax at 21:39:53 UTC; a signed payroll.posted event (run LH138-LIVE-1, period 2026-11) was accepted 202 and posted journal 16, and the November trial balance shows 2200 VAT payable credit 140.00 (the tax line) while the earlier runs stay on 2120 (800.00), so the mapping drives posting; the viewer gets 403 on the page and on POST SetMapping. A mapping to an account missing from the chart is refused at post time with the component and account named (automated test). 129 tests. Mappings are tenant settings (payroll.map.*), so no migration |
| S10 | LH-139 acks and reconciliation | **Done** (Dec 4 23:50, live on staging qa company at commit f0db34e): two signed payroll.posted events posted journal 17 and 18; /Integration/Reconciliation lists every run with PeopleHub total, posted total, difference and status, showing LH139-OK 1,000.00 vs 1,000.00 as agrees (green) and LH139-RED 300.01 vs 300.00 as mismatch (red), with the five earlier runs from before acks shown as no ack (grey) rather than a false red. GET /api/v1/acks with a linked key returned 200 with runId, eventId, journalId and both totals; without credentials it returned 401, and a cursor set one minute ahead returned an empty list. 134 tests incl. T1 replay stores one ack, T2 mismatch red, T3 sample green, T4 unlinked caller refused. Migration adds event_id and people_hub_total to payroll_postings |
| S3 | LH-030 journal entry screen /Finance/Journals | tested (Dec 4, 102 tests): balanced post, unbalanced rejected, viewer 403. Deploy and live check pending. Invoice, bill, receipt, payment and bank screens still missing |

## Live evidence, Dec 3 13:44 (staging, commit with login page)
- Sign-in page /Account/Login works; demo admin signs in (vault login, company 'demo').
- Signed in: /Approvals, /Finance/TrialBalance, /Jobs render (AR/EN toggle present). Data is empty on staging (no seeded journals yet).
- Not live-checked: 403 for a viewer, lockout (would lock the only admin), audit rows. Covered by automated tests only. S0/S1 stories stay 'in progress' until a seeded viewer user exists.

## Live evidence, Dec 3 14:08 (staging, qa company, throwaway viewer)
- Viewer (finance.view only): /Finance/TrialBalance 200, /Approvals 200, /Jobs 403 (needs users.manage). 403 check is live.
- Lockout: five wrong passwords at 13:50, then the correct password was refused (no session, 401 on pages). After the 15 min window the correct password signed in. Lockout is live.
- Audit: permission.denied rows are written by the same code path (tests cover it). No live read of the audit table yet, since there is no audit screen. Audit stays open until an audit viewer page exists.
- Bug found by this check and fixed: the QA seed picked the Viewer role across tenants (first run gave 403 everywhere).

## Live evidence, Dec 4 12:44 (staging, qa admin)
- /Audit?kind=permission.denied returned 200 with 6 permission.denied rows, in the qa company only. LH-015 closed.
