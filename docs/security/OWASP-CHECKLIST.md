# OWASP checklist (LH-091)

Reviewed Dec 5, 2026 against the code and the live staging site (https://ledgerhub-staging.onrender.com). Each line names where the control lives and how it is tested.

## A01 Broken access control
- Permissions are enforced by `RequirePermission` on every controller and re-checked in the services (`PermissionService`). Role checks are per action, not per page.
- Tenant isolation is enforced in the database, not only in code: every tenant-owned table has row-level security with a `tenant_id` policy (ADR-002), and `RlsTests` proves one company cannot read another's rows.
- Plan entitlements are a second gate (`RequireFeature`), tested in `EntitlementTests` and live-checked on staging (403 outside the plan).
- Platform operators are an allow-list in platform settings (`RequirePlatformOperator`); a company admin gets 403 on the console.
- Record-level access (approval chains, segregation of duties, delegations) is enforced in `WorkflowServices` with `SodRule` and tested in `Sprint4Tests`.

## A02 Cryptographic failures
- Passwords are hashed with PBKDF2 (`PasswordHasher`), never stored or logged. National IDs and IBANs are encrypted at rest (AES-GCM).
- HTTPS is enforced on staging (Render terminates TLS); HSTS is on outside development.
- Session cookies are `HttpOnly`, `SameSite=Lax`, `Secure` in production; the auth ticket is data-protected and expires.
- Provider webhooks are signature-checked before anything is settled (`BillingService.NotifyAsync`, tested in `BillingTests`).

## A03 Injection
- All data access is EF Core with parameterised SQL; the few raw statements (migrations, the load seeder) use interpolated parameters, never string concatenation of user input.
- Razor encodes output by default; no `Html.Raw` of user content.
- CSV import validates every row before writing and never executes cell content.

## A04 Insecure design
- Money paths are one-way and audited: journals are posted and reversed, never edited; documents carry an approval chain where the amount demands one.
- Limits that matter are server-side (rollback windows, trial and grace days, rate limits), not in the UI.

## A05 Security misconfiguration
- No secrets in the repository: configuration comes from environment variables, and `tools/ci/secrets-scan.sh` fails the build if a credential or `.env` file is committed.
- Production-style error handling: exceptions are logged, and the UI shows a message, not a stack trace.
- Security headers on every response: `X-Frame-Options: SAMEORIGIN`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`.

## A06 Vulnerable and outdated components
- `dotnet list package --vulnerable --include-transitive` runs in CI and fails the build on a known vulnerability.
- Upgrade to .NET 10 is tracked as LH-094.

## A07 Identification and authentication failures
- Login is rate limited per client and company (429 after the configured number of attempts, `RateLimit:LoginPerMinute`), tested in `WebSecurityTests` and live-checked on staging.
- Lockout after repeated failures (`FailedAccessCount`, `LockoutEndUtc`); sessions are revalidated against the security stamp.
- TOTP two-factor is available per user.

## A08 Software and data integrity failures
- Webhooks are signature-checked and idempotent; a duplicate delivery settles nothing twice (`BillingTests`).
- Payroll and integration events carry a contract version and a hash, verified before posting (`PayrollEventTests`).
- The outbox pattern keeps side effects tied to the transaction that wrote them (`OutboxTests`).

## A09 Security logging and monitoring failures
- Every write records an audit row with who, what, before and after (`AuditEntry`), including lifecycle, billing, import and console actions.
- Login success and failure, lockout, suspension and entitlement refusals are logged; `/Audit` shows the trail per company.
- Job failures surface in the job list and logs (`JobWorker`), and the outbox reports stuck messages.

## A10 Server-side request forgery
- The application makes no outbound HTTP calls from user input: integrations are inbound webhooks plus a pairing code, and the payment provider is a local interface with no URL supplied by a user.
- If an outbound call is added later, it must go through an allow-list; there is none to bypass today.

## Open items
- The 403-for-a-role-without-permission and audit-row checks pass in the automated suite but have not been repeated by hand on staging (noted in STATUS.md).
- No penetration test has been run; this is a code and configuration review.
