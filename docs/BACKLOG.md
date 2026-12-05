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

| S10-S12 | Expansion (approved by Ahmed Dec 4): S10 serve PeopleHub (inserted before S7), S11 projects, S12 finance depth | E13 completion LH-137..142, E14 LH-096..098, E15 LH-100..103 | stories/EXPANSION-2026-12-04.md |

Decisions (Ahmed, Dec 4): outbound events are pulled by PeopleHub from the signed outbox; S10 runs before S7; manufacturing-light deferred; e-receipt groundwork only.

Cross-cutting acceptance for every story: bilingual AR/EN strings, tenant isolation test, audit entry for changes, permission check, no hard-coded amounts or rates (configurable defaults).

## Open follow-ups (found while building, not yet scheduled)

| Story | Finding | Where |
|---|---|---|
| LH-143 | label the 109 form controls in 16 views outside the key pages (Inventory 25, Finance/Returns 16, Trade 16, Purchasing 11, Signup 7, Employees 6, Finance/Journals 5, Purchasing/Order 5, Notifications 4, WhatsApp 4, Portal 3, Payroll 2, Trade/Order 2, Approvals 1, Audit 1, Integration/Mapping 1), then widen the accessibility checklist test to those pages | audit/ACCESSIBILITY.md |
| LH-144 | find out why /Employees/Add on a freshly signed-up staging company creates no employee and shows no error (suspect the field encryption key is not set on staging), then fix the configuration or show the error | docs/STATUS.md LH-097 row |
| LH-145 | users and roles screen: a company cannot add a second user at all, so segregation of duties is impossible outside the tests (this blocked the live approval step of LH-103); add invite, role assignment, deactivate and a password reset | docs/STATUS.md LH-103 row |
