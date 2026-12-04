# Integration contracts (LH-135)

`v1/events.json` is the contract for events PeopleHub sends to LedgerHub (ADR-003). Each event lists required and optional fields with types and a sample payload.

Rules:
- Adding an optional field is compatible. Removing or retyping a required field, or adding a required one, is a breaking change and needs a new version folder (`v2`).
- `ContractTests` run in CI. They check that every sample matches the contract, that the LedgerHub processor accepts every sample, and that a breaking change (a missing required field) is detected.
- PeopleHub should run the same file against its own event builders. The copy of this file in that repo must match byte for byte.

## v1.1 (S10)
Adds `payroll.posted` (LH-137). Backward compatible: v1 events are unchanged. The handler ignores unknown extra fields, so PeopleHub can add fields without a new version.
