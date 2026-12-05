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
- LH-146 Session cookie over TLS. AC: the app trusts the proxy's `X-Forwarded-Proto`, so a request forwarded as HTTPS is seen as HTTPS; the auth cookie carries `Secure`, `HttpOnly` and `SameSite=Lax` on every real request; HSTS stays on outside development. A forced HTTPS redirect is deliberately not added: every request reaches the app through the proxy, which has already terminated TLS, so a redirect would only fire on a hop that cannot happen, and forcing `Secure` unconditionally would break every test client that speaks plain HTTP over the test host.
  Test cases written before the code (Dec 5):
  - T1 the cookie is Secure: signing in with `X-Forwarded-Proto: https` sets a cookie with the Secure flag, HttpOnly and SameSite=Lax.
  - T2 the forwarded scheme is trusted: a page request carrying `X-Forwarded-Proto: https` answers 200 rather than bouncing, and a signed-in request over the same header is served.
  - T3 staging keeps working: after deploy, /health, the login page and a signed-in page answer over HTTPS on staging, the sign-in response carries HSTS, and the session cookie on that response is marked Secure.
- LH-147 Data protection keys survive a restart. AC: the key ring is stored in the database instead of the container filesystem, so a restart, redeploy or idle spin-down does not sign users out; a key that cannot be loaded is reported rather than silently regenerated.
  Test cases written before the code (Dec 5):
  - T1 a session survives a new host: sign in through one web host, then build a second host over the same database and use the same cookie; the page answers 200 signed in instead of 401, which fails today because each host generates its own key ring.
  - T2 keys live in the database: after signing in, the key ring table holds at least one key row with its creation date, and the table is not tenant-scoped (it is platform data, like the plans).
  - T3 a bad key ring is visible: pointing the app at a key ring row that cannot be decrypted makes the failure surface (an error on the sign-in path or a logged failure), not a silent new key that invalidates every existing session.
- LH-148 Nightly encrypted backup. Ahmed approved it on Dec 5 and the destination is Neon's free object storage (5 GB per project), so this is in scope for the sprint. Approach: the Docker image gains the PostgreSQL client (pg_dump) so the job can take a real logical dump rather than hand-rolled SQL; the dump is streamed through AES-256-GCM with a key from the vault and written to the object-storage bucket; the job keeps the last N and writes an audit row per run; the runbook gains the restore steps and the drill. Credentials (bucket, key id, secret) go into the vault and Render env, never the repo. AC: a nightly job writes an encrypted logical dump of the production database to storage outside the database, keeps the last N, and the runbook records how to restore from it.
  Implemented differently, recorded Dec 5: the runtime image did not gain `pg_dump`; the dump and the restore both run in the app through `COPY ... TO STDOUT (FORMAT csv)` (`LogicalBackupService`), encrypted by `BackupCipher` (AES-256-GCM) and uploaded by `BackupRunner`. Same AC, one less moving part, and the restore is the mirror of the dump instead of a second tool.
  Test cases written before the code (Dec 5):
  - T1 the dump is written and encrypted: the job writes one file per night, the file is not readable without the key, and its size grows when a company posts a journal.
  - T2 retention: after N+1 runs only the last N dumps remain.
  - T3 restore: a dump restored into an empty database gives the same row counts for tenants, users, journals and journal lines, and /health answers on the restored data.
