# Platform admin guide (Sprint 1, service level)
There is no admin UI yet. These operations exist as tested services (PlatformService) and get screens in a later sprint.
- Create company: name, short login name, admin email, temporary password. Seeds roles (Admin, Accountant, Viewer), starter chart of accounts (editable data), approval defaults, and an `admin` user.
- Suspend company: a reason is required. Users of a suspended company cannot sign in. There is no hard delete.
- Plans: employee-count bands. Adding an employee beyond the band is blocked with a clear message; changing the plan lifts the block.
- Every create, update, delete and permission denial writes an audit row with user, tenant, time and before/after (secrets such as password hash are never logged). Tenant users cannot update or delete audit rows (enforced by database grants).
Sign in: POST /Account/Login (company, userName, password, totp when required). Lockout threshold and duration, and the login rate limit (`RateLimit:LoginPerMinute`), are configuration with defaults, not code constants.

## Subscription lifecycle and the platform console (LH-081)
`/Console` is the platform console. Only the emails in the platform setting `platform.operator.emails` get in (403 for everyone else); seed them with the `PLATFORM_OPERATORS` environment variable (comma separated), or edit the list on the console page.

Every company is in one of five states: Trial, Active, PastDue, Suspended, Archived.
- A company created through `/Signup` starts on a trial. The length is the platform setting `billing.trial_days` (default 14).
- When the trial ends the company is PastDue and keeps working for the grace days in `billing.grace_days` (default 7).
- After the grace days it is Suspended: users can still read their data, but every write returns 403 and signing in is refused. Reactivate it when it pays.
- Archived keeps the data for `retention.archived_days` (default 90). The console reports companies past the window by short name; nothing is deleted, because this product has no delete.
- "Run the clock now" on the console sweeps every company once (ended trials to past due, unpaid past due to suspended, retention report). Every change writes an audit row.
