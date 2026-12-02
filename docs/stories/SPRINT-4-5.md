# Sprint 4: Workforce and pairing
## Epic E5 Workforce (wedge)
### F5.1 Employees
- LH-040 Employees and contracts. AC: personal, job, cost-centre assignment with dates; national ID and IBAN encrypted at rest; employee cap by plan. Tests: T1 encrypted columns not readable in DB; T2 cap blocks; T3 assignment history kept.
### F5.2 Attendance
- LH-041 Attendance: manual and device. AC: shifts, manual entry with reason, ZKTeco bridge import with idempotent punches, late/early/overtime flags. Tests: T1 duplicate punch ignored; T2 overtime calc; T3 manual needs approval.
### F5.3 Leave
- LH-042 Leave types and ledger. AC: balances from a ledger (accrual, use, adjustment), approval chain, carry-over rule configurable. Tests: T1 accrual; T2 insufficient balance blocked; T3 carry-over.
### F5.4 Payroll
- LH-043 Payroll run with snapshots. AC: components (basic, allowances, deductions, overtime, loans), insurance and tax by country-settings values marked "experimental, not legally certified", run snapshot immutable after approval, segregation of duties. Tests: T1 net pay for a fixed example; T2 snapshot unchanged after settings change; T3 preparer cannot approve.
- LH-046 Loans and advances. AC: instalment schedule, auto deduction in payroll, early settlement. Tests: T1 schedule; T2 deduction; T3 early settle.
## Epic E13 Integration (first part)
- LH-130 Pairing, LH-131 signed webhook receiver, LH-132 employee and cost-centre sync (see SPRINT-0-1.md for ACs and tests).
- LH-136 Integration admin page. AC: shows link status, last event time, dead-letter count, rotate key. Tests: T1 rotate invalidates old key; T2 counts correct.

# Sprint 5: Posting and ETA
## Epic E5 completion
- LH-044 Payroll-to-GL posting (native, standalone mode). AC: approved run posts one balanced journal by cost centre using account mapping; idempotent; reversal supported. Tests: T1 balanced by cost centre; T2 replay no duplicate; T3 closed period rejected.
- LH-045 Labour cost report. AC: cost per cost centre, project and month incl. employer insurance and overtime; ties to ledger. Tests: T1 totals equal journal; T2 filter by project.
## Epic E8 Egypt compliance
- LH-050 Taxpayer profile and e-seal setup. AC: store ETA client credentials and certificate reference encrypted; connection test. Tests: T1 wrong credentials give clear error; T2 secrets never logged.
- LH-054 Item coding (GS1/EGS) mapping. AC: every invoice line has valid code when e-invoicing is on. Tests: T1 missing code blocks submit.
- LH-051 Invoice document builder and signing. AC: ETA document JSON per published SDK version; signature verified locally; deterministic output. Tests: T1 golden-file JSON for sample invoices; T2 signature verifies; T3 rounding matches ETA rules.
- LH-052 Submission and status polling on ETA preprod. AC: async submit, poll status, store UUID and long ID, QR/PDF link. Tests: T1 accepted flow; T2 rejected stores reasons; T3 timeout retried.
- LH-053 Error handling and resubmission, credit/debit notes. AC: rejected invoice editable and resubmittable; cancel within ETA window. Tests: T1 resubmit; T2 cancellation window.
- LH-055 E-receipt (B2C) groundwork behind a feature flag. AC: receipt document builder; off by default. Tests: T1 flag off no calls.
- Note: production certification needs a real taxpayer and ETA registration; sprint closes on preprod.
## Epic E13 completion
- LH-133 Payroll-to-ledger posting from PeopleHub events, LH-134 optional SSO, LH-135 contract tests (ACs in SPRINT-0-1.md).
