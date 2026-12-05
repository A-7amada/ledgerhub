# Sprint 13: Production readiness (Epic E16)

Scope chosen from docs/ops/PRODUCTION-PLAN.md. These stories make the app fit to run for a real company on the free tier; they land on staging first and production follows Ahmed's go.

- LH-145 Users and roles. AC: a company admin adds a user with a name, email and role, changes a user's role, deactivates a user, and resets a password; a deactivated user cannot sign in; the last remaining admin cannot be deactivated or demoted; every change is audited; the screen needs `users.manage`. This is what makes segregation of duties real (an expense claim needs a second approver) and it is the only way a company gets a second user at all.
  Test cases written before the code (Dec 5):
  - T1 add and sign in: an admin adds a user "sam" with the Accountant role and a password set on the form; sam signs in and reaches the ledger, and the users list shows sam as active with that role.
  - T2 role change takes effect: changing sam to Viewer makes a finance post refused with 403 on the next request without signing in again, and changing back restores it.
  - T3 deactivate and the last admin: deactivating sam stops his sign-in with a clear message; the admin cannot deactivate or demote the last active admin, and the attempt is refused with a message naming the rule.
  - T4 password reset and audit: a reset by an admin sets a new password that works and the old one no longer does; every add, role change, deactivate and reset writes one audit row naming the actor, the target and what changed.
  - T5 tenant isolation and permission: company B sees only its own users; a user without `users.manage` gets 403 on the page and on every post.
  - UsersUiTests drives the screen: add a user through the form, see them in the list, deactivate them, and check a viewer gets 403 on the posts.
- LH-146 Session cookie over TLS. AC: the app reads the proxy's forwarded headers, marks the auth cookie `Secure`, `HttpOnly` and `SameSite=Lax`, and redirects plain-HTTP requests to HTTPS; HSTS stays on outside development.
  Test cases written before the code (Dec 5):
  - T1 the cookie is Secure: signing in over a request that carries `X-Forwarded-Proto: https` sets a cookie with the Secure flag, HttpOnly and SameSite=Lax, and the same sign-in without the forwarded header (plain HTTP) does not hand out a session cookie at all but redirects to HTTPS.
  - T2 forwarded headers are honoured: a request with `X-Forwarded-Proto: https` is treated as HTTPS by the app (no redirect loop, the login page answers 200), and a plain HTTP request to a page answers a 307 to the https URL.
  - T3 staging keeps working: after deploy, /health, the login page and a signed-in page all answer over HTTPS on staging, and the response carries HSTS.
- LH-147 Data protection keys survive a restart. AC: the key ring is stored in the database instead of the container filesystem, so a restart, redeploy or idle spin-down does not sign users out; a key that cannot be loaded is reported rather than silently regenerated.
  Test cases written before the code (Dec 5):
  - T1 a session survives a new host: sign in through one web host, then build a second host over the same database and use the same cookie; the page answers 200 signed in instead of 401, which fails today because each host generates its own key ring.
  - T2 keys live in the database: after signing in, the key ring table holds at least one key row with its creation date, and the table is not tenant-scoped (it is platform data, like the plans).
  - T3 a bad key ring is visible: pointing the app at a key ring row that cannot be decrypted makes the failure surface (an error on the sign-in path or a logged failure), not a silent new key that invalidates every existing session.
- LH-148 Nightly encrypted backup (planned, starts only if Ahmed chooses it over Neon's 6-hour history). AC: a nightly job writes an encrypted logical dump of the production database to storage outside the database, keeps the last N, and the runbook records how to restore from it.
  Test cases written before the code (Dec 5):
  - T1 the dump is written and encrypted: the job writes one file per night, the file is not readable without the key, and its size grows when a company posts a journal.
  - T2 retention: after N+1 runs only the last N dumps remain.
  - T3 restore: a dump restored into an empty database gives the same row counts for tenants, users, journals and journal lines, and /health answers on the restored data.
