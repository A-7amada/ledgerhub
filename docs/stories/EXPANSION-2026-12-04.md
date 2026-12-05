# LedgerHub expansion: competitors, competitive edge, gap analysis, stories (2026-12-04)

Status: DRAFT for Ahmed's review. Docs only: nothing implemented, nothing pushed (the builder agent owns the repo and is mid-sprint). Based on a clone of A-7amada/ledgerhub at commit 653b576 (2026-12-04 20:19).

Ahmed's ask (WhatsApp 2026-12-04 20:56): expand LedgerHub, look at the competitors and our competitive advantage, and most importantly it must serve PeopleHub, then write the stories. Rules in force: free infra only; stories with acceptance criteria and test cases before code; Epics > Features > Sprints; done means implemented + tested + deployed; PeopleHub has priority, LedgerHub in parallel.

Pairs with the PeopleHub-side file STORIES-DIFFERENTIATORS-2026-12-04.md (D1 explainable payroll, D2 PeopleHub + LedgerHub, D3 Telegram bot). This file is the LedgerHub side of D2 plus the expansion.

## 1. Competitors (Egyptian SME accounting/ERP, prices as vendors state them)

| Vendor | Starting price | ETA e-invoice | HR/payroll | Notes for us |
|---|---|---|---|---|
| Daftra | EGP 733/mo (489.50/mo billed yearly) | Integrated, no extra fee | Basic HR and payroll module | The default Arabic choice; wide modules, offline POS desktop app |
| Wafeq | EGP 966/mo Starter (invoicing only; 805 yearly); Plus 1,386; Premium 2,490 | Egypt article says auto-submission; no dedicated ETA page | Payroll mentioned | Clean accounting, 40+ reports, EGP pricing |
| Odoo | US$7.25/user/mo yearly (first year, $8.95 list); One App Free | Egypt localization yes, but needs USB signing key + IoT proxy | Full HR apps, per-user priced | Deepest catalogue; per-user pricing hurts labour-heavy firms; partner fees extra |
| Dopave | Free plan (3 users); Accounting EGP 790/mo, Inventory 790, POS 590, HR 400, Manufacturing 890 | Builds ETA documents, submits through an integrator you connect | HR add-on | Arabic-first, modular pricing; no e-receipt yet |
| Edara | US$5/user + US$29 base/mo (yearly) | Only in Ultimate ($12/user + $79) | Not a focus | Strong inventory; e-commerce connectors |
| Zoho Books | Free under US$50k revenue; Standard US$10/org/mo yearly | Not listed for Egypt | No | Services/freelancers only in Egypt |
| ERPNext | Free self-hosted; Frappe Cloud from US$5/mo | Not listed; Egyptian implementers sell connectors | Yes (HRMS) | Needs in-house technical staff |
| From the Dec 2 research | Hunt ERP from EGP 1,000/mo; NAMRA from EGP 499/mo; Zemam; Aetheria; ILORA US$99/mo for 12 seats; Qimmah (pre-customers) | Most claim ETA | Weak everywhere | The generic "Arabic ERP with ETA" slot is crowded at EGP 500-1,000/mo |

Honest read (unchanged from Dec 2, confirmed by the October 2026 price comparison): a new entrant with the same generic pitch loses on price and trust. Nobody in the EGP 500-2,500 band has deep HR, real approval chains, or labour cost tied to the ledger.

## 2. Our competitive advantage

1. **Workforce-to-ledger with PeopleHub (the wedge, and Ahmed's priority).** PeopleHub is deeper than any HR module in this price band: ZKTeco attendance, leave ledger, configurable approval cycles, payroll snapshots with segregation of duties, loans, performance, delegation, and soon explainable payroll (D1). LedgerHub turns that into accounting: approved payroll, advances and expense claims post automatically to the GL by cost centre and project. Daftra's HR is "basic", Odoo charges per user, Wafeq's payroll is accounting-adjacent. This is the differentiator.
2. **The bundle.** Buy PeopleHub or LedgerHub alone, add the other in minutes by pairing. One platform admin, one bill, upgrade path both directions (docs/GO-TO-MARKET.md).
3. **Approvals and audit depth at SME price.** Configurable chains, delegation, segregation of duties, append-only audit across every module. SME competitors are shallow here.
4. **Band pricing, not per user.** Shop-floor and site workers are free self-service users. Odoo and Edara charge per user; that kills labour-intensive buyers (factories, contractors, distributors with 30-500 staff: our target).
5. **ETA native path plus country layer.** E-invoice builder and signing already built (experimental); e-receipt groundwork behind a flag; KSA/UAE later without rewrites.
6. **Arabic-first RTL, bilingual**, built for Egypt first rather than localized as an afterthought.

## 3. Gap analysis (code at 653b576 vs what "serves PeopleHub" needs)

| Area | Exists today | Missing |
|---|---|---|
| Pairing, API keys, HMAC webhook receiver | LH-130/131 built and live-checked; /Integration admin live (LH-136); idempotency, retry, dead-letter | Nothing here |
| Inbound event handlers | employee.upsert, employee.terminate, costcentre.upsert (contract v1, docs/contracts/v1/events.json) | Unknown event types throw to the dead-letter queue. No payroll.posted, advance, loan or expense-claim handlers |
| Account mapping | Nothing (no entity, no screen) | PeopleHub D2 (US-D2-002) maps payroll components to LedgerHub account codes; LedgerHub must own the mapping table, validate codes against the tenant's chart, and refuse unmapped postings with a clear error |
| Payroll posting from PeopleHub | LH-133 story written, not built. Native payroll-to-GL (LH-044) is Done live | The whole inbound path: contract v1.1, handler, journal creation, acknowledgement |
| Acknowledgement and reconciliation | Nothing | PeopleHub US-D2-006 expects acknowledged totals per run; LedgerHub has no ack store, no ack endpoint, no reconciliation screen |
| Outbound to PeopleHub | OutboxEvent entity and PublishCostCentreAsync (signed) exist | No dispatcher worker, no pull endpoint (only /api/v1/pair and /api/v1/webhooks exist), no PeriodClosed or ProjectOpened/Closed events (ADR-003 direction 3) |
| SSO (LH-134) | Story written | Not started |
| Contract tests (LH-135) | LedgerHub side Done (events.json, samples, breaking-change detection) | AC needs the same suite in the PeopleHub repo CI: PeopleHub-side work |
| Project/job costing | Nothing (no Project entity); LH-045 labour report has no project filter for this reason | Projects, employee-project assignment, project margin. LH-075 (S7) assumes this exists |
| Finance depth vs competitors | GL, AR/AP, cheques, bank rec, reports | No fixed assets/depreciation, no budgets, no recurring journals: all standard in Daftra, Odoo and Edara |
| Expense claims | Nothing | Employee expense claims with approval and posting; must share one journal shape with the PeopleHub expense.approved event |

Nothing above is built, so nothing is redone; every story below is new work.

## 4. Stories (Epics > Features > Sprints)

Numbering continues the backlog: E13 additions take LH-137+, new epics E14 (projects) LH-096+ and E15 (finance depth) LH-100+. Sprints continue from S9: S10, S11, S12. Cross-cutting acceptance for every story (from docs/BACKLOG.md) applies: bilingual AR/EN, tenant isolation test, audit entry, permission check, configurable defaults, no hard-coded amounts.

### Sprint S10: Serve PeopleHub end to end (Epic E13 completion) — highest priority
This is the sprint Ahmed's "most importantly it serves PeopleHub" maps to. The PeopleHub D2 stories (S11/S12 on the PeopleHub side) cannot finish without it.

Feature F13.4 Payroll posting from PeopleHub:
- **LH-137 payroll.posted v1 contract and handler.** As a linked company I want an approved PeopleHub run to become one balanced journal. AC: contract v1.1 adds payroll.posted (run id, period, calculation version, lines per cost centre and component with account codes, totals, currency) to docs/contracts with examples; handler creates one journal via the account mapping; idempotent on tenant + run id + calculation version; a correction event reverses and reposts, never overwrites; unknown new fields ignored (forward compatible); closed period refuses with a clear dead-letter reason and an admin-visible alert; contract tests extended. Tests: T1 golden event posts a journal that ties to the trial balance; T2 replay creates no duplicate; T3 correction produces reversal plus new entry; T4 tampered signature rejected; T5 unknown event type still dead-letters cleanly; T6 closed-period refusal names the period.
- **LH-138 Account mapping per tenant.** As an admin I map payroll components (basic, allowances, overtime, employer and employee insurance, tax, advances, loans, net payable) to my chart's account codes. AC: mapping entity and admin screen (FinanceManage); posting blocked with the unmapped component named; default mapping to the Egyptian chart template seeded on pairing; changes audited with before/after; mapping survives key rotation. Tests: T1 unmapped component blocked and named; T2 seed defaults exist after pairing; T3 audit rows; T4 tenant A's mapping invisible to tenant B.
- **LH-139 Acknowledgement and reconciliation.** As HR/finance I want proof PeopleHub and LedgerHub agree. AC: ack stored per run (event id, journal id, totals, timestamp); authenticated GET /api/v1/acks lets PeopleHub pull acks; reconciliation screen lists runs with PeopleHub totals vs posted journal totals, green/red; ties to the LH-045 labour report. Tests: T1 ack idempotent on replay; T2 mismatch flagged red; T3 sample run reconciles green; T4 ack endpoint refuses an unlinked caller.

Feature F13.5 Money events beyond payroll:
- **LH-140 advance.approved, loan.approved and expense.approved v1.** As a linked company, approved advances, loans and expense claims in PeopleHub post here. AC: each event type in the contract with examples; each posts its journal (employee receivable / expense / payable) through the mapping; idempotent; visible on the reconciliation screen. Tests: T1 each event posts balanced; T2 duplicate ignored; T3 unmapped account blocked and named.

Feature F13.6 Outbound to PeopleHub:
- **LH-141 Outbound event channel.** As PeopleHub I want LedgerHub events. AC: outbox dispatcher (job-queue worker) signs with the link secret; PeopleHub pulls via authenticated GET /api/v1/outbox with a cursor (pull chosen because both products sleep on the free tier: see decision 1); PeriodClosed, CostCentreChanged (PublishCostCentreAsync exists, wire it in), ProjectOpened/Closed (after E14) emitted; retry then dead-letter; every delivery audited. Tests: T1 signed outbox event verifies against the shared secret; T2 cursor paging returns each event once; T3 closing a period emits PeriodClosed; T4 poison delivery dead-letters.
- **LH-142 Integration health page.** Extends LH-136. AC: last event age, dead-letter count with alert styling, per-event-type counts, ack lag per run. Tests: T1 counts match seeded events; T2 viewer role gets 403.

### Sprint S11: Projects and labour costing (Epic E14) — fills the LH-045 gap
Feature F14.1 Projects:
- **LH-096 Projects (job orders).** Code, name, optional customer, dates, status; linked to a cost centre. AC: deactivate instead of delete once used; code unique per tenant. Tests: T1 duplicate code rejected; T2 used project cannot be deleted; T3 tenant isolation.
  Test cases written before the code (Dec 5):
  - T1 duplicate code rejected: creating a second project with a code already used in the same company is refused and names the code, while the same code in another company is accepted.
  - T2 used project cannot be deleted: an unused project can be deleted; once a document points at it, delete is refused and says to close it instead, and closing then reopening changes only the status while the project keeps its history.
  - T3 tenant isolation: company A's projects are invisible to company B in the service and in a direct query under B's tenant context.
Feature F14.2 Labour on projects:
- **LH-097 Employee-project assignment and payroll allocation.** As finance I want labour cost split by project. AC: dated assignment (like cost-centre assignment); payroll posting splits journal lines by project when an assignment exists; LH-045 labour report gains the project filter it is missing; PeopleHub-synced employees assignable (read-only records stay read-only otherwise). Tests: T1 split sums equal the run totals; T2 report equals GL; T3 employee on two projects in one month splits correctly.
  Test cases written before the code (Dec 5):
  - T1 split sums equal the run totals: posting an approved run where employees carry project shares produces journal lines tagged with those projects, and the debit and credit totals still equal the run's gross plus employer insurance, with each project's share within a cent of its percentage.
  - T2 report equals GL: the labour cost report filtered to one project equals the sum of that project's payroll expense debits in the journal, and the unfiltered report still equals the whole run.
  - T3 employee on two projects in one month splits correctly: an employee assigned 60/40 to two projects has their cost split 60/40, the two parts add back to the employee's total, and an employee with no assignment stays unassigned rather than being forced onto a project.
- **LH-098 Project margin report.** Revenue (invoices linked to the project) vs labour and stock issued to the project. AC: sample project margin equals a manual calculation; export CSV. Tests: T1 margin fixture; T2 empty project shows zeroes, not an error.
  Test cases written before the code (Dec 5):
  - T1 margin fixture: for a project with a posted invoice of 10,000 net, a stock issue of 2,000 at cost and one worker assigned 60 percent of a payroll line, the report shows revenue 10,000, labour 60 percent of that worker's cost, stock 2,000 and margin equal to a hand calculation, and the CSV export carries the same numbers.
  - T2 empty project shows zeroes, not an error: a project with no invoice, no stock and no labour appears with zero revenue, cost, margin and a zero margin percentage instead of being left out or throwing.

### Sprint S12: Finance depth to match the competitors (Epic E15)
Feature F15.1 Fixed assets:
- **LH-100 Fixed assets and depreciation.** As an accountant I want an asset register with monthly depreciation. AC: asset, category, cost, purchase date, straight-line first (method configurable per category); monthly run posts one journal; disposal posts gain/loss; register report ties to the GL. Tests: T1 depreciation schedule for a fixed example; T2 disposal mid-life; T3 register equals GL balances.
Feature F15.2 Budgets:
  Test cases written before the code (Dec 5):
  - T1 depreciation schedule for a fixed example: a machine costing 12,000 with a four-year life and no residual value, in service from the first of January, depreciates 250 a month; the schedule lists 48 months, the first monthly run posts exactly one journal debiting the category's depreciation expense account and crediting its accumulated depreciation account for 250, and the last month brings net book value to zero without going below it.
  - T2 disposal mid-life: an asset with cost 12,000 and 4,500 accumulated depreciation sold for 8,000 posts one journal that clears cost and accumulated depreciation, records the 8,000 proceeds and posts the 500 gain to the disposal account; a sale for 7,000 posts a 500 loss instead; either way the asset shows as disposed in the register and its posted history stays readable.
  - T3 register equals GL: the asset register report's total cost equals the cost account balance in the trial balance and its total accumulated depreciation equals the accumulated depreciation account balance, both overall and per category, and the register's net book value equals the difference.
  - T4 the monthly run is idempotent and period-aware: running the same month twice posts nothing the second time, a month in a closed period is refused with the period named, and an asset bought mid-month starts depreciating in the month it was purchased.
  - T5 tenant isolation and permissions: company A's assets, categories and depreciation journals are invisible to company B in the service and in a direct query under B's tenant context, a role without the finance permission gets 403 on the register and on the run, and a category with a different life depreciates over its own life rather than a hard-coded one.
- **LH-101 Budgets per cost centre per year.** Monthly amounts; budget vs actual report. AC: over-budget is a warning flag only (blocking configurable, default off). Tests: T1 report ties to GL actuals; T2 flag flips at the configured threshold.
Feature F15.3 Recurring entries:
  Test cases written before the code (Dec 5):
  - T1 the report ties to the GL actuals: a cost centre budgeted 1,000 a month for twelve months shows actuals equal to the sum of that cost centre's expense debits in the trial balance for the same twelve months, per month and for the year, and the variance is budget minus actual with overspend shown as a positive number.
  - T2 the over-budget flag flips at the configured threshold: with the warning threshold at 100 percent a month is flagged only once its actuals pass its budget, at 90 percent it is flagged once actuals pass 90 percent of budget, and the flag is a warning only, so posting an invoice or a journal that pushes a cost centre over its budget still succeeds.
  - T3 budgets are per company, editable and never guessed: company B sees neither company A's budgets nor its report, changing one month's amount changes that month's variance and the year total, and a cost centre with no budget line for a month shows the actual with a blank budget instead of a zero budget.
  - T4 permissions and period handling: a role without the finance permission gets 403 on the budget screen and on the report, a viewer can read both, and actuals for a closed month stay what the ledger says rather than changing when a later budget is edited.
- **LH-102 Recurring journals.** Template plus frequency, generated by the job queue. AC: generates on schedule; skips a closed period with an alert; audited. Tests: T1 monthly template generates 12 entries; T2 closed period skipped and alerted.
Feature F15.4 Expense claims (native):
  Test cases written before the code (Dec 5):
  - T1 a monthly template generates its entries: a monthly template dated the tenth with two lines (500 expense against cash) run for the whole of 2026 posts 12 journals, one in each month on the tenth, each balanced at 500, and a second run of the same period posts nothing more.
  - T2 a closed period is skipped and alerted: with 2026-03 closed, a run through the year posts January and February only, records an alert that names the template and the closed period, and keeps the template active so later months still generate; once the period is reopened and the job runs again, March is posted.
  - T3 the runs are audited and traceable: every generated journal carries the template as its source, the template's last generated period moves forward, and the audit log holds a row for each generation and each skip with the template name and the period.
  - T4 templates are validated and per company: a template with no lines or with unbalanced lines is refused and says which problem it is, a deactivated template generates nothing, and company B sees neither company A's templates nor the journals they produced.
- **LH-103 Employee expense claims.** As an employee I submit a claim with lines and receipt attachments; it follows the approval chain and posts to the ledger as payable to the employee. AC: same journal shape as LH-140's expense.approved so PeopleHub-sourced and native claims reconcile identically; employee sees only own claims. Tests: T1 approved claim posts balanced; T2 self-approval blocked; T3 native and PeopleHub-sourced claims reconcile on one screen.

  Test cases written before the code (Dec 5):
  - T1 an approved claim posts balanced: a claim of 300 with two lines (200 travel, 100 meals) and a stored receipt, submitted by an employee and approved by their manager, posts one journal that debits the expense account of each line and credits the employee payable account once for 300, carries the claim as its source, and shows as approved on the employee's own list.
  - T2 self-approval is blocked: the employee who submitted a claim cannot approve it, the attempt is refused with a message naming the rule and leaves the claim pending, and a second approver can then approve and post it.
  - T3 native and PeopleHub-sourced claims reconcile on one screen: a native approved claim and an expense.approved event with the same lines produce the same journal shape (the same expense debits and the same single credit to the employee payable account), and both appear on one reconciliation screen with matching totals and a green match.
  - T4 an employee sees only their own claims and companies stay apart: an employee user sees their own claims and is refused another employee's claim by id, a role without the finance permission cannot approve, and company B sees neither the claims nor the journals.
### Later candidates (not written as stories yet; decision 3)
Manufacturing light (BOM, production order, labour and material per order: links to Ahmed's carton-factory interest; Odoo, Daftra and Edara all have it, but it is big scope), e-receipt completion (LH-055, needs a real taxpayer), POS, and the already-planned S7 self-service/WhatsApp stories (LH-070 to LH-075).

## 5. Decisions for Ahmed (numbered; recommendation first)

1. **Outbound transport to PeopleHub:** (a) PeopleHub pulls a signed outbox with a cursor [recommended: both products sleep on Render's free tier, pull survives sleep and needs no always-on receiver]; (b) LedgerHub pushes signed webhooks to a PeopleHub receiver.
2. **Sprint order:** (a) insert S10 (serve PeopleHub) right after the current S5/S6 close, before S7 self-service [recommended: the PeopleHub D2 build depends on it, and it is Ahmed's stated priority]; (b) keep the published order and append S10 after S9.
3. **Manufacturing light:** (a) defer the decision until S12 is done [recommended]; (b) write its stories now.
4. **E-receipt (B2C):** keep groundwork only until a real taxpayer exists [recommended] vs start ETA onboarding now.

## Coordination and honest notes

- Repo coordination: this file was written docs-only against a read-only clone. Suggest committing it as docs/stories/EXPANSION-2026-12-04.md (or docs/EXPANSION.md) after the builder's current work lands, and adding one row to docs/BACKLOG.md then. No production code touched.
- Competitor prices are what vendors publish (checked Oct-Nov 2026 via the sources below); verify on the vendor page before quoting them to a customer. The Dopave comparison is competitor-authored; its per-vendor facts cite the vendors' own pages.
- ETA production certification still needs a real taxpayer and the ETA process; nothing here changes that.
- Payroll values remain experimental, not legally certified (unchanged).
- Nothing in this file is done under Ahmed's definition of done; all stories are new.

## Sources
- https://www.dopave.net/blog/best-accounting-software-egypt (7-way Egypt comparison, prices as published Oct 2026)
- https://sbs-me.com/compare/daftra-alternative-egypt/ (Daftra plans EGP 733/mo, verified on daftra.com/plans 2026-11-06)
- https://www.wafeq.com/en-eg/pricing (Wafeq Egypt pricing in EGP)
- https://www.daliva.ai/en/eg/e-invoicing (13 ETA e-invoice providers compared)
- https://www.growaxis.net/insights/erp-companies-egypt-2026 (17 ERP companies in Egypt)
- docs/MARKET-AND-PLAN.md (Dec 2 research: Odoo, Hunt, Zemam, NAMRA, Aetheria, ILORA, Qimmah; eta.gov.eg compliance references)
- PeopleHub side: STORIES-DIFFERENTIATORS-2026-12-04.md (D1-D3, D2 contract expectations), docs/adr/ADR-003-peoplehub-integration.md, docs/contracts/v1/events.json
