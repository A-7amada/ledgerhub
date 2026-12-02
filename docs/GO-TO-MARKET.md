# Go-to-market notes (proposal; prices are placeholders for the owner to set)

Goal: sell PeopleHub and LedgerHub both standalone and as a bundle, on one platform admin and billing model.

## Packages
1. PeopleHub standalone: HR, attendance, payroll, approvals. Plans by employee-count band.
2. LedgerHub standalone: finance, sales, purchasing, inventory, ETA. Plans by company size band (employees plus invoice volume), not per user.
3. Bundle (PeopleHub + LedgerHub): both products, payroll-to-ledger posting, cost-centre labour reports, optional SSO. Priced below the sum of both (bundle discount set by the owner).

## Rules
- Each product works fully alone. Integration is switched on by pairing (ADR-003), never required.
- Upgrade paths: a PeopleHub customer can add LedgerHub and pair in minutes; a LedgerHub customer can add PeopleHub and import employees.
- One billing identity per customer, two entitlements. Platform admin shows both products per company.
- Entry offer: free pilot with employee cap (reuses PeopleHub trial and plan caps).
- Pricing reference points: Odoo Standard about $25 to $31 per user per month; Egyptian SME ERPs from about EGP 500 to 1,000 per month. Our band-based pricing avoids per-user cost for shop-floor staff.
- Targets: factories, contractors, distributors, retail chains with 30 to 500 staff.

## Open decisions for the owner
- Band thresholds and prices. Bundle discount. Trial length. Payment channel (Paymob/Fawry) timing.
