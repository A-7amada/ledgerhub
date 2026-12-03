# Integration with PeopleHub (ADR-003)

1. A LedgerHub admin creates a one-time pairing code (valid 24 hours). The service stores only its hash.
2. PeopleHub calls `POST /api/v1/pair` with `{ "code": "...", "companyId": "..." }` and receives `keyId`, `apiKey` and `signingSecret` once. Only hashes and an encrypted secret are stored.
3. PeopleHub sends events to `POST /api/v1/webhooks` with headers `X-LedgerHub-Key-Id`, `X-LedgerHub-Key` and `X-LedgerHub-Signature` (hex HMAC-SHA256 of the raw body with the signing secret). Body: `{ "id": "unique-event-id", "type": "...", "data": { ... } }`.
4. Event types: `employee.upsert`, `employee.terminate`, `costcentre.upsert`. Unknown types fail, retry with backoff, then go to the dead-letter list.
5. Duplicate event ids are ignored (HTTP 200 with `duplicate: true`). Bad key or signature gives 401.
6. Cost centres created here are written to a signed outbox for PeopleHub to pull. The pull endpoint is not built yet.
7. Rotating the key makes the old key and secret stop working immediately.

Required env: `LEDGERHUB_DATA_KEY` (base64, 32 bytes). Without it the integration endpoints and the job worker stay off. Never commit it.
