# Sprint 6: Trade and stock
## Epic E6 Sales and purchasing
- LH-060 Quote > order > delivery > invoice. AC: status flow, partial deliveries, price lists, discounts with approval limit. Tests: T1 partial delivery then invoice remainder; T2 price list date range; T3 discount over limit routes to approval.
- LH-061 Purchase request > order > receipt > bill. AC: request approval chain, receipt updates stock, three-way match. Tests: T1 over-receipt blocked by tolerance; T2 mismatch flagged.
- LH-063 Returns and credit notes. AC: sales and purchase returns reverse stock and ledger. Tests: T1 return restores stock and posts reversal.
## Epic E7 Inventory
- LH-062 Warehouses, stock moves, WAC valuation. AC: moves create ledger entries; negative stock blocked by setting; valuation report ties to ledger. Tests: T1 WAC recalculation; T2 negative blocked; T3 report equals GL.
- LH-064 Stocktake. AC: count sheets, variance approval, adjustment journal. Tests: T1 variance posts adjustment; T2 unapproved does not post.
- LH-065 Batches and expiry (optional per item). AC: FEFO picking, expiry alerts. Tests: T1 FEFO order; T2 expired not pickable.
- LH-066 Transfers between warehouses. AC: in-transit state. Tests: T1 receive completes.

# Sprint 7: Self-service and insight
## Epic E9 Self-service and channels
- LH-070 Worker portal. AC: payslips, attendance, leave requests, mobile-friendly, AR/EN. Tests: T1 worker sees only own data; T2 leave request enters approval chain.
- LH-071 Notifications centre. AC: in-app plus email/WhatsApp channels by preference; templates AR/EN. Tests: T1 preference respected.
- LH-072 WhatsApp bot (payslip, leave, approve/reject). AC: number-to-user verified by one-time code; approvals need confirm step; free-tier provider limits documented. Tests: T1 unverified number refused; T2 approve updates item; T3 audit written.
## Epic E10 Reporting and analytics
- LH-073 Dashboards by role (owner, finance, HR). AC: KPIs load under 3 s on seeded data. Tests: T1 numbers tie to reports; T2 the role decides the cards; T3 under 3 s with a lot of rows. Done Dec 5: /Dashboard, /Dashboard/Finance (finance.view) and /Dashboard/People (hr.view); see docs/STATUS.md.
  Test cases written before the code (Dec 5):
  - T1 numbers tie to the reports: on a company with one posted invoice of 10,000 and one posted expense of 4,000, the owner dashboard shows revenue 10,000, expenses 4,000 and net income 6,000, and those three numbers equal `IncomeStatementAsync` for the same period; receivables on the dashboard equal the sum of the unpaid invoice balances, and payables equal the sum of the unpaid bill balances.
  - T2 the role decides the cards: an owner sees revenue, expenses, net income, receivables and payables; a finance user sees the same money cards; an HR user sees headcount, attendance exceptions and leave requests awaiting approval and no money card; a user with neither permission sees no dashboard card, and a direct request to a card's route that the role does not hold answers 403. Arabic renders the same cards right-to-left with Arabic labels.
  - T3 the page stays under 3 seconds on the seeded data: on the 100,000-invoice seed company the owner dashboard answers in under 3 seconds in the test host, and the live check records the real time on staging. The KPI queries are aggregate (a count or a sum per card), not a per-invoice loop.
- LH-074 Report builder basics: saved filters, Excel/PDF export, scheduled email. Tests: T1 scheduled run via job queue; T2 saved filter round-trip; T3 exports carry the same rows; T4 email goes through the notification channel. Done Dec 5: /Reports, see docs/STATUS.md.
  Test cases written before the code (Dec 5):
  - T1 a saved report runs on schedule through the job queue: a saved trial balance for January to March 2026 with a weekly schedule enqueues one `reports.scheduled` job when its next run is due, running that job writes one run row with the row count and the file name, and a second run inside the same period is skipped by the marker instead of producing a duplicate run.
  - T2 a saved filter round-trips: a filter (report key, date range, cost centre, grouping) is saved, appears in the list with its schedule, reopens into the same values, and produces the same rows as running the same filter directly against the report service.
  - T3 the exports carry the same rows: the run stores a CSV with a header row and one row per report row, the screen offers the same rows as an Excel file and a PDF, and the file name carries the report key and the period. The Excel file opens as a workbook with the header row and the same number of data rows; the PDF carries the report title and the same row count.
  - T4 email goes through the notification channel: when the saved report has recipients the run hands the file to the notification service and records what it did, and with no recipients the run only stores the file. On a deployment with no email provider configured the run records that it could not send rather than failing the job.
- LH-075 Labour cost vs revenue by project/cost centre. AC: uses E5 and E3 data. Tests: T1 sample project margin; T2 the cost-centre roll-up adds up; T3 the numbers come from E5 and E3. Done Dec 5: /Reports/Labour, see docs/STATUS.md.
  Test cases written before the code (Dec 5):
  - T1 a sample project margin: a project whose posted invoice is 10,000 net and whose payroll split carries 2,000 of gross plus employer insurance shows revenue 10,000, labour 2,000 and margin 8,000 with a 80 percent margin, and the cost-centre view puts the same 10,000 and 2,000 on that project's cost centre.
  - T2 the roll-up adds up: the cost-centre rows' revenue and labour equal the sum of the project rows, projects with no cost centre land in one Unassigned row, and a cost centre with no project shows zeroes rather than disappearing.
  - T3 the numbers come from E5 and E3: the labour figure equals the sum of gross plus employer insurance of the payroll lines split to the project (the same split the payroll posting writes to the ledger), and the revenue equals the posted invoices' net for the period, so a draft invoice does not count.

# Sprint 8: Billing and onboarding (Epic E11)
- LH-080 Plans by size band and product entitlements (LedgerHub, PeopleHub, bundle). AC: entitlement flags control module access; bundle enables integration features. Tests: T1 module hidden without entitlement; T2 bundle unlocks posting from PeopleHub.
- LH-081 Trial and lifecycle (trial, active, past due, suspended, archived). AC: trial length configurable; read-only on suspension; data kept by retention setting. Tests: T1 expiry flips state; T2 suspended is read-only.
- LH-082 Subscription payments (Paymob/Fawry) behind a provider interface. AC: webhook idempotent; failed payment moves to past due after grace. Tests: T1 duplicate webhook; T2 grace period.
- LH-083 Onboarding wizard. AC: company profile, chart template, opening balances, first users. Tests: T1 wizard completes and seeds.
- LH-084 Data import (customers, suppliers, items, opening balances, employees) with dry run and rollback. AC: validation report before commit; rollback within window. Tests: T1 dry run no writes; T2 rollback removes batch.
  Test cases written before the code (Dec 5):
  - T1 dry run writes nothing: an import of two customers and one bad row (missing name) previews Created 2, Errors 1 with the row number and the reason, and the database still holds none of them.
  - T2 rollback removes the batch: after a commit of the same file, rolling the batch back within the rollback window leaves no imported customer, and the batch shows Rolled back; a rollback after the window is refused with a clear message.
  - Import kinds: customers (name, phone, email), suppliers (name, phone), items (code, name EN, name AR, unit, sale price), opening balances (account code, debit, credit, date) and employees (name, hire date, salary). Every kind validates the whole file first and reports per row; nothing is written until the commit step, and every commit writes one batch with its rows so it can be undone.

- LH-085 Usage metering and platform billing view. Tests: T1 usage matches events.
  Test cases written before the code (Dec 5):
  - T1 usage matches events: a company that posts 3 sales invoices dated inside the period and 2 journals posted inside it reports exactly 3 invoices, 2 journals, its user count and its employee count for that period, and 0 invoices and 0 journals for a period before it.
  - T2 the platform billing view: /Console/Billing, open to platform operators only, lists every company with its plan, subscription state, the period's usage and what it was invoiced and paid in the period, with the totals; a user who is not a platform operator gets 403.

# Sprint 9: Hardening and upgrade (Epic E12)
- LH-090 Load test on staging with seeded 100k invoices. AC: p95 under agreed targets, report committed. Tests: scripted run.
  Test cases written before the code (Dec 5):
  - T1 scripted run: the load seeder adds 100,000 draft sales invoices to one company in server-side batches, the script then signs in and drives the Sales list, Trial balance, Journals and Import pages for a fixed number of requests, and the run writes a committed report with p50 and p95 per page, the error count and the pass or fail against the targets.
  - Targets agreed for the free tier: p95 at or under 3.0 s per page and no 5xx across 60 requests at 3 concurrent clients; the seeded invoices must show in the sales list and the trial balance must still balance.
  - The seeder is a platform-operator action on the console: a user who is not an operator gets 403, and a company with no customer is refused with a clear message.
- LH-091 Security review: dependency scan, OWASP checklist, secrets scan in CI, rate limits. Tests: CI gates.
  Test cases written before the code (Dec 5):
  - T1 CI gates: the workflow runs a dependency vulnerability scan and a secrets scan after the tests, and either step fails the build when it finds something; the secrets scanner exits non-zero on a file holding a credential and zero on this repository.
  - T2 the review exists and is checked: docs/security/OWASP-CHECKLIST.md covers all ten OWASP categories with the control and its test for each, the live staging responses carry the headers the checklist claims, and login is still rate limited (429) after the configured number of attempts.
- LH-092 Backup and restore drill. AC: daily encrypted backup; restore to a fresh branch verified by row counts and a smoke test. Tests: T1 restore smoke test passes.
  Test cases written before the code (Dec 5):
  - T1 restore smoke test passes: a restore of the staging database into a fresh branch is verified by comparing row counts for the core tables (tenants, users, sales invoices, journals) with the source and by a smoke test against the restored data (health, sign-in, trial balance), and the drill is written up with the counts and the times.
  - The backup runs daily and encrypted at the provider; the runbook records where it lives, how to restore, and how long a restore takes.
- LH-093 Observability: metrics, alerts doc, dead-letter visibility. Tests: T1 metrics endpoint exposes job series.
  Test cases written before the code (Dec 5):
  - T1 metrics endpoint exposes job series: /metrics returns Prometheus text with one series per job state (queued, running, failed, done), plus outbox depth, companies by subscription state and the process uptime, and a user who is not a platform operator gets 403.
  - The alerts document names what to watch (failed jobs, outbox backlog, 5xx rate, database size), the threshold for each and what to do, and the job list shows dead letters with their last error.
- LH-094 Upgrade to .NET 10. AC: full test suite green, no behavior change, staging soak. Tests: full regression.
  Test cases written before the code (Dec 5):
  - T1 the solution targets .NET 10: every project in the solution declares net10.0, the SDK band is pinned in global.json, and the container build and CI both use the 10.0 images and SDK.
  - T2 the app runs on the .NET 10 runtime: the test host reports a major version of 10, so the suite itself is executing on the new runtime rather than an older one with a newer target framework.
  - T3 full regression, no behavior change: the whole suite passes unchanged on .NET 10, and staging serves the same pages after the upgrade (health, sign-in, sales list, trial balance, metrics) with the .NET 10 runtime reported.
- LH-095 Accessibility and RTL audit. Tests: T1 key pages pass checklist.
  Test cases written before the code (Dec 5):
  - T1 key pages pass the checklist: the sign-in page, the sales list, the trial balance, the import page and the platform billing view each declare a language and a direction, every form control carries a label, every table has header cells, and switching to Arabic turns the page right-to-left with Arabic text while keeping the same structure.
  - The audit document records, per page, what was checked, what was fixed and what is still a known gap.
