# ADR-003 Integration between LedgerHub and PeopleHub
Status: proposal, to be discussed with the owner before implementation.

Goal: the two products work alone and together. A company on both gets one flow from people to ledger.

Options per concern (recommendation first):
1. Transport. REST API v1 with per-tenant API keys plus signed webhooks (HMAC) for events. Alternative: shared database (rejected: breaks isolation and independent deploys).
2. Events (PeopleHub to LedgerHub): PayrollRunApproved, EmployeeCreated/Updated/Terminated, CostCentreAssigned, AttendanceSummaryClosed. Events carry an idempotency key and a version. Failed deliveries retry then go to the dead-letter queue.
3. Events (LedgerHub to PeopleHub): CostCentreCreated/Changed, ProjectOpened/Closed, PeriodClosed (blocks payroll edits in closed periods).
4. Tenant mapping. A link record per company pair (PeopleHub company id, LedgerHub tenant id), created by an admin on both sides with a one-time pairing code. Mismatched or unlinked tenants are rejected.
5. SSO. OpenID Connect: LedgerHub trusts PeopleHub as identity provider for linked tenants (optional). Users map by verified email. Local login stays available.
6. Payroll-to-ledger posting. On PayrollRunApproved LedgerHub creates one balanced journal per run: debit salary expense by cost centre, credit payroll payable, taxes and insurance payable, loans receivable. Account mapping is configurable per tenant. Posting is idempotent by run id; a reversal event reverses the journal. Closed periods reject posting with a clear error.
7. Contracts. Versioned JSON schemas in the repo, contract tests on both sides.
8. Security. Keys scoped per tenant and per direction, rotated from admin, every call audited, rate limited. No raw national ID or IBAN crosses the boundary.
Consequences: PeopleHub needs an outbound webhook publisher and a pairing screen (changes in its own backlog, after its priority work).
