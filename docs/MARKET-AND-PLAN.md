# ERP SaaS: market research and project plan (working name: LedgerHub)

Prepared Dec 2, 2026 for Ahmed. Research from public vendor pages (links at the end). Vendor claims are marketing, not audited.

## 1. What the market looks like

**Global ERPs (what "modules" means to buyers)**
- SAP S/4HANA, SAP Business One, Oracle NetSuite, Dynamics 365 (Finance/SCM, Business Central), Odoo, Acumatica, Zoho One, ERPNext.
- Common module set: Finance/GL/AP/AR, Sales, Purchasing, Inventory/Warehouse, Manufacturing (BOM/MRP/Quality), CRM, Projects/Timesheets, HR/Payroll, POS, eCommerce/Website, Helpdesk, Analytics, AI assistant.
- Odoo is the price benchmark: Standard $24.90/user/month first year ($31.10 list), Custom $49 ($61 list), all apps included. Customer/supplier portal users are free.
- SAP B1, NetSuite, Acumatica: quote only. Implementation often costs 2 to 5 times the licence (ilora.app, a competitor, so treat as indicative).

**Egypt and MENA challengers (your real competition)**
- Daftra (from EGP 489/month, Arabic, ETA, basic HR), Hunt ERP (from EGP 1,000/month), Zemam (IFRS ledger, POS, cheques, ETA), NAMRA (from EGP 499/month, 14-day trial, ETA/ZATCA), Aetheria (48 modules, Egyptian Arabic AI, industry suites), ILORA ($99/month for 12 seats, WhatsApp inbox), Dopave (Free for 3 members, 50+ modules), Qimmah (4-country, ZATCA/ETA, Postgres RLS, no customers yet).
- Honest read: the generic "Arabic ERP with ETA" slot is crowded and cheap (EGP 500 to 1,000 a month). A new entrant with the same pitch loses on price and on trust.

**Compliance barrier (also your moat if you get it right)**
- Egyptian Tax Authority: all taxpayers must join e-invoicing (B2B) under Ministerial Decision 323/2022: e-seal certificate, item coding, API integration. E-receipt (B2C) is rolled out in phases by ETA decisions (e.g. Decision 361/2025). Source: eta.gov.eg, sdk.invoicing.eta.gov.eg.
- Qimmah publishes that its ETA transmission is "switched off pending certification". Expect ETA onboarding to take real calendar time. Start it early.

## 2. Gaps competitors leave open

1. HR and payroll are the weak module almost everywhere (Daftra "basic", Zemam "partial", Odoo "limited" in the Egypt comparison). PeopleHub already has deep HR: attendance with ZKTeco devices, leave ledger, approval cycles, payroll snapshots with segregation of duties, loans, performance, delegation.
2. Few vendors tie workforce cost to the ledger and to jobs. Payroll posting to GL, labour cost per project/branch/production order is manual in most SME tools.
3. Approvals and audit are shallow in SME ERPs. PeopleHub has configurable approval chains, audit log, field-level privacy.
4. Per-user pricing hurts labour-heavy firms (warehouse hands, site workers). Odoo charges even for employees with no login unless "light user".

## 3. Recommended competitive edge

**Positioning: "Workforce-to-ledger ERP for labour-intensive Egyptian SMEs"** (factories, contractors, distributors, retail chains with 30 to 500 staff).

- Wedge module: best-in-Egypt HR, attendance and payroll (reuse PeopleHub concepts), then finance, inventory, sales/purchasing.
- Differentiators:
  1. Payroll, attendance and overtime post automatically to the GL and to cost centres, projects or production orders (labour cost per job, live).
  2. Configurable approval engine across every module (purchase, expense, leave, payroll, price override) with segregation of duties and a full audit trail.
  3. Pricing by company size band, not per user. Employees and shop-floor workers are free self-service users.
  4. Native ETA e-invoice and e-receipt, plus country-settings layer so KSA (ZATCA) and UAE come later without rewrites.
  5. WhatsApp-first self-service for workers (attendance exceptions, payslip, leave, approvals) and Arabic-first UX.
  6. Row-level-security multi-tenancy, field encryption and tenant-isolated backups as selling points to mid-size buyers.
- Not the wedge: heavy discrete manufacturing, multi-country consolidation, a 48-module breadth race.

**Alternatives if you prefer** (decision 2 below): (A) vertical ERP for contractors, (B) distribution/wholesale with van sales and cheques, (C) manufacturing workshops (links to your carton-factory idea).

## 4. Architecture (same concept as PeopleHub)

- ASP.NET Core 8 MVC (later .NET 10), Clean Architecture: Domain / Application / Infrastructure / Web. One module = one bounded context with its own folder and no circular references.
- Neon PostgreSQL, multi-tenant with row-level security (non-owner app role), per-tenant settings and country layer.
- Platform admin console: companies, plans, usage, suspension, audit.
- Shared platform kernel extracted from PeopleHub: auth, 2FA, roles/permissions, approval engine, audit log, notifications, job queue with dead-letter and correlation IDs, export, bilingual RTL UI, field encryption.
- Hosting on free tier (Render + Neon), per your free-infra rule. Daily encrypted backups.
- Process rules you set: stories with acceptance criteria and test cases before code, Epics > Features > Sprints, done means implemented + tested + deployed, work on main for the build phase.
- Decision for you: new separate repo (recommended) that starts from a copy of the kernel, with the kernel extracted to a shared package after Sprint 3. HR module is imported from PeopleHub concepts, not shared tables.

## 5. Epics and features

| Epic | Features |
|---|---|
| E1 Platform kernel | Solution scaffold; tenancy + RLS; auth/2FA/roles; platform admin; plans and quotas; audit log; job queue; i18n AR/EN RTL; CI + staging |
| E2 Master data | Company/branches/cost centres; chart of accounts (Egyptian template); items and units; customers/suppliers; tax codes and ETA item codes; currencies |
| E3 Finance | General ledger and journals; AR invoicing; AP bills; payments, cheques lifecycle; bank reconciliation; periods and closing; financial statements |
| E4 Approval and workflow engine | Configurable chains; delegation; reminders/escalation; segregation of duties |
| E5 Workforce (wedge) | Employees; attendance (device + manual); leave; payroll runs; loans; payroll-to-GL posting; labour cost allocation |
| E6 Sales and purchasing | Quotes, orders, deliveries; purchase requests, orders, receipts; price lists; returns |
| E7 Inventory | Warehouses; stock moves; valuation (WAC first); stocktake; batches/expiry |
| E8 Egypt compliance | ETA e-invoice (sign, submit, status); e-receipt; VAT and withholding returns data; ETA sandbox certification |
| E9 Self-service and channels | Worker portal; WhatsApp bot (payslip, leave, approvals); notifications |
| E10 Reporting and analytics | Dashboards; labour cost per cost centre; AR/AP ageing; Excel/PDF export |
| E11 Billing and go-to-market | Plans by size band; standalone and bundle entitlements; trial; Paymob/Fawry subscription payments; onboarding wizard; data import |
| E13 PeopleHub integration | Pairing; webhooks; employee and cost-centre sync; payroll-to-GL posting; optional SSO; contract tests |
| E12 Hardening | Load test; security review; backup restore drill; .NET 10 upgrade |

## 6. Sprints (two weeks each, scope by story count, ordered by dependency)

**Sprint 0: Foundation (start here)**
- LH-001 Create repo, solution layout, Clean Architecture projects, CI build + tests.
- LH-002 Bilingual layout shell (AR RTL / EN) with Nile palette reuse.
- LH-003 Neon dev + staging databases, EF migrations, tenant column convention.
- LH-004 Docs: README, BLUEPRINT, ADR-001 (stack), ADR-002 (tenancy), story/test-case templates.

**Sprint 1: Tenancy and security**
- LH-010 Tenant model with RLS and isolation test. LH-011 Auth with lockout and TOTP 2FA. LH-012 Roles and page permissions. LH-013 Platform admin: create/suspend company. LH-014 Plans and size-band quotas. LH-015 Audit log.

**Sprint 2: Master data and approval engine**
- LH-020 Company, branch, cost centre. LH-021 Egyptian chart of accounts template. LH-022 Items, units, tax codes. LH-023 Customers and suppliers. LH-024 Approval chain engine. LH-025 Job queue with dead-letter.

**Sprint 3: Finance core**
- LH-030 Journals and GL posting service. LH-031 Periods and closing. LH-032 AR invoice with VAT. LH-033 AP bill. LH-034 Trial balance and ledger reports.

**Sprint 4: Workforce wedge**
- LH-040 Employees. LH-041 Attendance and ZKTeco bridge. LH-042 Leave. LH-043 Payroll run with snapshots. LH-044 Payroll posting to GL by cost centre. LH-045 Labour cost report.

**Sprint 5: ETA compliance**
- LH-050 Item coding and e-seal setup. LH-051 Invoice document builder + signing. LH-052 Submission and status polling on ETA preprod. LH-053 Error handling and resubmission. (Production certification needs a real taxpayer and ETA process.)

**Sprint 6: Sales, purchasing, inventory**
- LH-060 Quote > order > delivery > invoice. LH-061 Purchase request > order > receipt > bill. LH-062 Stock moves and WAC valuation. LH-063 Stocktake.

**Sprint 7 onward:** WhatsApp worker self-service, dashboards, billing and trial, import wizard, hardening and .NET 10 upgrade.

## 7. Detail for Sprint 0 and 1 stories (acceptance criteria and test cases)

**LH-001 Repo and scaffold**
- AC: solution builds; four layers with dependency rule enforced by architecture test; CI runs build + tests on push; main branch protected from failing builds.
- Tests: T1 clean build passes; T2 architecture test fails if Domain references Infrastructure; T3 CI red on a deliberately failing test.

**LH-003 Databases**
- AC: migrations apply on empty DB; every tenant-owned table has TenantId; staging separate from dev.
- Tests: T1 migrate from zero; T2 reflection test lists tenant-owned entities without TenantId (must be empty).

**LH-010 Tenant isolation**
- AC: app role is non-owner; RLS policy on all tenant tables; query without tenant context returns zero rows.
- Tests: T1 two tenants, A cannot read B; T2 no context returns none; T3 insert with wrong TenantId rejected.

**LH-011 Auth**
- AC: lockout after configurable failures; TOTP optional per user, mandatory per role by setting; rate limit on login.
- Tests: T1 lockout and unlock; T2 wrong TOTP rejected; T3 rate limit returns 429.

**LH-013 Platform admin**
- AC: create company seeds roles, approval defaults, chart template; suspend blocks login with reason; no hard delete.
- Tests: T1 create seeds expected rows; T2 suspended tenant login blocked; T3 audit entry written.

(Other stories get the same format when their sprint opens, per your story-first rule.)

## 8. Risks

- Crowded market: win on wedge depth and labour-cost-to-ledger, not breadth.
- ETA certification and legal accuracy of payroll tax/insurance need a specialist and a real taxpayer.
- Free-tier hosting limits (sleep, DB size) are fine for demo and pilot, not for paying customers at scale.
- Solo build capacity: two products (PeopleHub + this) split effort. Recommend keeping PeopleHub on its current path and starting LedgerHub Sprint 0 and 1 in parallel.

## 9. Decisions needed from Ahmed

1. Wedge: workforce-to-ledger (recommended) / contractors / distribution / manufacturing workshops.
2. Repo: new separate repo from a kernel copy (recommended) / extend PeopleHub.
3. Name: keep "LedgerHub" as a placeholder / you choose.

## Sources
- https://ilora.app/en/best-erp-egypt/ (Egypt price/feature table, competitor-authored)
- https://www.odoo.com/pricing and https://morsa.ai/guides/odoo-pricing (Odoo prices, checked Oct 2026)
- https://snmdigitechconsulting.com/blog/snm-insights-1/odoo-vs-other-erp-systems-in-2026-business-central-netsuite-sap-business-one-acumatica-erpnext-and-zoho-one-9
- https://www.bafflesol.com/post/erp-software-comparison
- https://itconnect.ae/compare/
- https://getzemam.com/en , https://www.getnamra.com/en/erp-system , https://www.dopave.net/ , https://qimmaa.com/en , https://www.aetheria.solutions/en/solutions/arabic-erp-software/
- https://eta.gov.eg/ar/node/1381 , https://sdk.invoicing.eta.gov.eg/start/ , https://eta.gov.eg/ar/news/sdwr-qrar-rqm-361-lsnt-2025-alkhas-balmrhlt-alfryt-alawly-mn-almrhlt-alryysyt-altast-lmnzwmt
