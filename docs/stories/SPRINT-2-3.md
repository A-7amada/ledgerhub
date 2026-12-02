# Sprint 2: Master data and workflow
## Epic E2 Master data
### F2.1 Organization
- LH-020 Company, branches, cost centres. AC: tree of cost centres per company; code unique per tenant; deactivate instead of delete when used. Tests: T1 duplicate code rejected; T2 used cost centre can only be deactivated; T3 tenant B cannot see A's tree.
### F2.2 Chart of accounts
- LH-021 Egyptian chart template. AC: seeded on company creation; accounts typed (asset, liability, equity, income, expense); posting vs group accounts; editable per tenant. Tests: T1 seed count matches template; T2 cannot post to a group account; T3 code uniqueness.
### F2.3 Items and tax
- LH-022 Items, units, conversions, tax codes (VAT, withholding), ETA item code field. AC: item has unit and tax code; conversion factors positive; ETA code optional until e-invoicing enabled. Tests: T1 unit conversion; T2 invalid factor rejected; T3 tax rate change is dated, old documents keep old rate.
### F2.4 Parties
- LH-023 Customers and suppliers. AC: tax ID validation (Egypt 9 digits), credit limit, payment terms, multiple contacts and addresses. Tests: T1 invalid tax ID; T2 duplicate tax ID warns; T3 credit limit stored.
### F2.5 Currencies
- LH-026 Currencies and rates. AC: base currency EGP; manual rate per date; documents store the rate used. Tests: T1 rate lookup by date; T2 missing rate blocks foreign document with clear message.
## Epic E4 Approval and workflow engine
- LH-024 Approval chains. AC: chain per document type with ordered steps (role or user), amount thresholds, parallel step option; request, approve, reject with reason; requester cannot approve own item. Tests: T1 threshold routes to correct chain; T2 self-approval blocked; T3 reject returns to requester; T4 audit rows written.
- LH-027 Delegation and reminders. AC: user delegates approvals for a date range; reminder after configurable business hours and escalation after a second limit (defaults 24 and 48, configurable). Tests: T1 delegate sees item; T2 reminder fires at threshold; T3 escalation to next role.
- LH-028 Segregation of duties rules. AC: configurable pairs (create+approve, approve+pay) that one user cannot hold on the same document. Tests: T1 violation blocked; T2 rule off allows.
## Epic E1 additions
- LH-025 Job queue with dead-letter. AC: durable jobs, retry with backoff, dead-letter after max attempts, correlation ID in logs, jobs page shows dead letters. Tests: T1 retry then success; T2 poison job lands in dead-letter; T3 correlation ID present.

# Sprint 3: Finance core (Epic E3)
### F3.1 General ledger
- LH-030 Journals and posting service. AC: balanced entries only; posted entries immutable (reverse instead of edit); source document link. Tests: T1 unbalanced rejected; T2 edit posted blocked, reversal creates mirror; T3 posting to inactive account rejected.
- LH-031 Fiscal periods and closing. AC: open/closed periods; closed blocks posting; reopen needs permission and audit. Tests: T1 post in closed period rejected; T2 reopen audited.
### F3.2 Receivables
- LH-032 Sales invoice with VAT. AC: lines, discounts, tax per line, totals rounded per rule (decimal, no floats), approval if over threshold, posts AR, revenue, VAT payable. Tests: T1 totals with mixed tax rates; T2 rounding cases; T3 posting lines balanced; T4 credit note reverses.
- LH-035 Customer receipts and allocation. AC: partial and over payments, allocate to invoices, unallocated balance kept. Tests: T1 partial; T2 over-payment creates credit; T3 unallocate.
### F3.3 Payables
- LH-033 Supplier bill with VAT and withholding. AC: three-way match flag when purchasing exists; posts AP, expense/stock, input VAT. Tests: T1 posting; T2 withholding deducted; T3 duplicate supplier invoice number warns.
- LH-036 Supplier payments and cheques lifecycle. AC: cheque states (issued, deposited, cleared, bounced); bounce reverses allocation. Tests: T1 full lifecycle; T2 bounce reopens invoice.
### F3.4 Bank and reports
- LH-037 Bank accounts and reconciliation. AC: import CSV statement, match by amount/date/reference, manual match, reconciled flag locks lines. Tests: T1 auto-match; T2 unmatched list; T3 locked line cannot change.
- LH-034 Core reports: trial balance, general ledger, AR/AP ageing, income statement, balance sheet. AC: per period and cost centre; export Excel/PDF; totals tie to the ledger. Tests: T1 TB debits equal credits; T2 balance sheet balances; T3 ageing buckets.
