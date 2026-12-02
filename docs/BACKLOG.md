# Backlog index: Epics > Features > Sprints
Status: draft for owner review. Wedge (workforce-to-ledger) is the owner-agreed direction; prices and legal values are placeholders.
Rule: a story is done only when implemented, tested (written test cases) and deployed to staging/live. Partial never counts.

| Sprint | Theme | Epics / features | Story file |
|---|---|---|---|
| S0 | Foundation | E1 scaffold, i18n shell, DB, docs | stories/SPRINT-0-1.md |
| S1 | Tenancy and security | E1 RLS, auth, roles, platform admin, plans, audit | stories/SPRINT-0-1.md |
| S2 | Master data and workflow | E2 all, E4 approval engine, E1 job queue | stories/SPRINT-2-3.md |
| S3 | Finance core | E3 GL, periods, AR, AP, payments, reports | stories/SPRINT-2-3.md |
| S4 | Workforce and pairing | E5 employees, attendance, leave, payroll; E13 pairing, webhooks, sync | stories/SPRINT-4-5.md |
| S5 | Posting and ETA | E5 payroll-to-GL, labour cost; E8 ETA; E13 posting, SSO, contracts | stories/SPRINT-4-5.md |
| S6 | Trade and stock | E6 sales and purchasing; E7 inventory | stories/SPRINT-6-9.md |
| S7 | Self-service and insight | E9 portal, WhatsApp; E10 dashboards and reports | stories/SPRINT-6-9.md |
| S8 | Billing and onboarding | E11 plans, bundle entitlements, payments, import, wizard | stories/SPRINT-6-9.md |
| S9 | Hardening and upgrade | E12 load, security, restore drill, .NET 10 | stories/SPRINT-6-9.md |

Cross-cutting acceptance for every story: bilingual AR/EN strings, tenant isolation test, audit entry for changes, permission check, no hard-coded amounts or rates (configurable defaults).
