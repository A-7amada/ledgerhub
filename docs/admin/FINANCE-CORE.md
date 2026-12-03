# Finance core (Sprint 3)

Service level today (no screens yet). All money is `decimal`, rounded to 2 places away from zero per line.

- Posting: `LedgerService.PostAsync`. Entries must balance, the period must be open, accounts must be active posting accounts. Posted journals are never edited. Fix by `ReverseAsync`.
- Periods: `ClosePeriodAsync`, `ReopenPeriodAsync` (needs `periods.reopen`, reason required, audited).
- Sales: draft, submit (posts, or waits for approval when a `sales_invoice` approval chain matches the amount), credit note reverses the journal. Receipts allocate to invoices. Over-payments stay as unallocated credit.
- Purchases: bills post expense, input VAT, AP and withholding payable. Cheques move Issued, Deposited, Cleared or Bounced. A bounce reverses the issue journal and removes the allocation.
- Bank: import CSV `date,amount,reference`, auto-match, manual match, reconcile. Reconciled lines are locked.
- Reports: trial balance, general ledger, ageing, income statement, balance sheet. CSV export only for now.
- Older companies get new chart accounts and the Admin permission through `PlatformService.UpgradeCompanyAsync` (runs at staging seed).
