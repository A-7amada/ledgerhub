# Integration with PeopleHub (ADR-003)

1. A LedgerHub admin creates a one-time pairing code (valid 24 hours). The service stores only its hash.
2. PeopleHub calls `POST /api/v1/pair` with `{ "code": "...", "companyId": "..." }` and receives `keyId`, `apiKey` and `signingSecret` once. Only hashes and an encrypted secret are stored.
3. PeopleHub sends events to `POST /api/v1/webhooks` with headers `X-LedgerHub-Key-Id`, `X-LedgerHub-Key` and `X-LedgerHub-Signature` (hex HMAC-SHA256 of the raw body with the signing secret). Body: `{ "id": "unique-event-id", "type": "...", "data": { ... } }`.
4. Event types: `employee.upsert`, `employee.terminate`, `costcentre.upsert`, `payroll.posted`, `advance.approved`, `loan.approved`, `expense.approved` (contract v1.2 in `docs/contracts/v1/events.json`). Unknown types fail, retry with backoff, then go to the dead-letter list.
5. Duplicate event ids are ignored (HTTP 200 with `duplicate: true`). Bad key or signature gives 401.
6. Cost centres created here are written to a signed outbox for PeopleHub to pull. The pull endpoint is not built yet.
7. Rotating the key makes the old key and secret stop working immediately.
8. Payroll account mapping (LH-138): each company maps the ten payroll components to accounts in its own chart on `/Integration/Mapping`. Opening the page needs `users.manage` (like the rest of the integration admin); saving needs `settings.manage`. Defaults are seeded when a pairing is created: basic, allowances, overtime and employerInsurance to 5000; employerInsuranceDue and employeeInsurance to 2110; tax to 2120; advances and loans to 1300; netPayable to 2100. Mappings are tenant settings under `payroll.map.<component>`, so no migration is needed. Every change writes an audit entry `payroll.map.update` naming the component and the before/after account. If a mapped account is missing from the chart, the payroll event is refused with a message naming the component and the account instead of posting to a missing account.

Required env: `LEDGERHUB_DATA_KEY` (base64, 32 bytes). Without it the integration endpoints and the job worker stay off. Never commit it.

## Acks and reconciliation (LH-139)

Every `payroll.posted` event that posts leaves an ack: the event id, the journal id, the PeopleHub declared debit total (the sum of the debit-side component amounts as sent), the posted journal total, and the time. Replays do not create a second ack.

PeopleHub pulls acks with the same credentials it sends events with:

    GET /api/v1/acks?after=2026-12-04T21:00:00Z
    X-LedgerHub-Key-Id: <key id>
    X-LedgerHub-Key: <api key>

`after` is optional and exclusive on the ack time. A caller whose key is not an active link gets 401. Each row: `runId`, `calcVersion`, `period`, `eventId`, `journalId`, `netPayable`, `peopleHubTotal`, `postedTotal`, `status`, `superseded`, `ackedUtc`. `status` is `green` when the two totals agree within half a cent, `red` when they do not, and `unknown` for rows posted before acks existed.

`/Integration/Reconciliation` shows the same rows in the UI (opening it needs `users.manage`, like the rest of the integration admin).

## Money events (LH-140)

`advance.approved`, `loan.approved` and `expense.approved` each post one journal on the date in `approvedOn` (today when it is missing):

- advance: debit `advances` (default 1300 Employee loans), credit `settlement` (default 1010 Bank)
- loan: debit `loans` (default 1300), credit `settlement` (default 1010)
- expense claim: debit `expense` (default 5000), credit `expensePayable` (default 2100)

These three components appear on `/Integration/Mapping` next to the payroll components and are stored the same way (`payroll.map.<component>`). A mapped account that is missing from the chart blocks the posting with a message naming the component and the account. A second delivery of the same approval (a new event id with the same business id) does not post twice: the journal description carries the business id and is checked first. The journals appear on `/Integration/Reconciliation` under "Money events from PeopleHub".

## Outbound events (LH-141)

Events flow back to PeopleHub as a signed outbox that PeopleHub pulls:

- Creating a cost centre or closing a fiscal period queues a job (`outbox.publish`). Companies with no active PeopleHub link queue nothing.
- The worker signs the envelope with the link's signing secret (hex HMAC-SHA256 of the raw payload, same scheme as inbound) and stores it in the outbox. A job that keeps failing retries with backoff and then dead-letters on /Jobs.
- `GET /api/v1/outbox?after=<cursor>&limit=100` with `X-LedgerHub-Key-Id` and `X-LedgerHub-Key` returns the next page: `id`, `type`, `payload`, `signature`, `createdUtc`, `cursor`. Pass the last `cursor` back as `after` to continue; an empty list means nothing new. A caller whose key is not an active link gets 401.
- Every pull writes an `outbox.pull` audit row with the page size and cursor, and every queued event writes `outbox.ready` once the worker has signed it.

Event types published today: `costcentre.upsert`, `period.closed`. Projects follow once E14 lands.

## Health page (LH-142)

`/Integration/Health` (same `users.manage` gate as the rest of the integration admin) answers "is the link healthy": last event received, event count, dead letters (red badge when any exist), events per type, and the ack lag for each payroll run in minutes, computed as ack time minus the time the webhook was received.
