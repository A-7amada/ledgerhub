# Integration contracts (LH-135)

`v1/events.json` is the contract for events PeopleHub sends to LedgerHub (ADR-003). Each event lists required and optional fields with types and a sample payload.

Rules:
- Adding an optional field is compatible. Removing or retyping a required field, or adding a required one, is a breaking change and needs a new version folder (`v2`).
- `ContractTests` run in CI. They check that every sample matches the contract, that the LedgerHub processor accepts every sample, and that a breaking change (a missing required field) is detected.
- PeopleHub should run the same file against its own event builders. The copy of this file in that repo must match byte for byte.

## v1.1 (S10)
Adds `payroll.posted` (LH-137). Backward compatible: v1 events are unchanged. The handler ignores unknown extra fields, so PeopleHub can add fields without a new version.

## v1.2 (S10, LH-140)
Adds `advance.approved`, `loan.approved` and `expense.approved`. Backward compatible: nothing in v1.1 changed. Each carries a business id (`advanceId`, `loanId`, `claimId`), the employee's external id, the amount and the currency, with `approvedOn`, `category` and `costCentreCode` optional. PeopleHub's copy of this file must be refreshed to v1.2 before it sends these types.

## Outbound (LedgerHub to PeopleHub, LH-141)
Outbound events reuse the same envelope and signature scheme and are pulled from `GET /api/v1/outbox`. Published today: `costcentre.upsert` and `period.closed` (payload `{ year, month }`).
