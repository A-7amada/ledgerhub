# Platform admin guide (Sprint 1, service level)
There is no admin UI yet. These operations exist as tested services (PlatformService) and get screens in a later sprint.
- Create company: name, short login name, admin email, temporary password. Seeds roles (Admin, Accountant, Viewer), starter chart of accounts (editable data), approval defaults, and an `admin` user.
- Suspend company: a reason is required. Users of a suspended company cannot sign in. There is no hard delete.
- Plans: employee-count bands. Adding an employee beyond the band is blocked with a clear message; changing the plan lifts the block.
- Every create, update, delete and permission denial writes an audit row with user, tenant, time and before/after (secrets such as password hash are never logged). Tenant users cannot update or delete audit rows (enforced by database grants).
Sign in: POST /Account/Login (company, userName, password, totp when required). Lockout threshold and duration, and the login rate limit (`RateLimit:LoginPerMinute`), are configuration with defaults, not code constants.
