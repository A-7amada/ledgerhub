# Production plan (plan only, Dec 5, 2026)

Status: EXECUTED Dec 5, 2026 on Ahmed's go (WhatsApp "Go للاتنين", 17:55). The Neon production project, the Render service, its environment variables and the first deploy are live at https://ledgerhub-prod.onrender.com; see the production section in docs/STATUS.md for the smoke results and the open gaps. Staging keeps running exactly as it is.

## Shape

| Piece | Today (staging) | Proposed (production) |
|---|---|---|
| Web app | Render free Docker service `ledgerhub-staging`, Frankfurt, no auto-deploy | New Render free Docker service `ledgerhub-prod`, same repo and Dockerfile, branch `main`, Frankfurt, no auto-deploy |
| Database | Neon project `ledgerhub`, free, AWS us-east-2 | New Neon project `ledgerhub-prod`, free, AWS eu-central-1 (same region family as Render Frankfurt) |
| Data separation | Demo, QA and nile load companies | No seed or demo data; real companies only |
| Secrets | Render env vars | Vault entries plus Render env vars; same names |
| Deploy | Manual Deploy > Deploy latest commit | Same, plus a pre-deploy Neon branch whenever the release carries a migration |

Why a separate Neon project rather than a branch of the staging project: separate credentials and connection limits, separate 1 GB storage and 100 CU-hour allowance, and no chance that a branch operation on staging touches production. The free plan allows 100 projects, so this costs nothing.

## Environment variables on the production service

Set these in Render; the values for the secrets come from the vault, never from chat or the repo.

- `LEDGERHUB_DB_HOST`, `LEDGERHUB_DB_USER`, `LEDGERHUB_DB_NAME` (neondb), `LEDGERHUB_DB_PASSWORD` (secret, vault)
- `LEDGERHUB_DATA_KEY`: fresh base64 32 bytes (secret, vault). Without it the PeopleHub endpoints and the job worker stay off and employee records that need field encryption fail.
- `LEDGERHUB_MIGRATE=1` (apply migrations at boot)
- `PLATFORM_OPERATORS`: the email address(es) allowed into /Console (billing, companies, settings). Ahmed supplies the addresses.
- `RateLimit__LoginPerMinute=10` (optional, defaults are fine)
- Left unset on purpose: `LEDGERHUB_SEED_COMPANY`, `LEDGERHUB_SEED_PASSWORD`, `LEDGERHUB_SEED_QA_*`, `LEDGERHUB_WORKER=0`.

## Migration and RLS runbook (production)

1. Before deploying a release that carries a migration, create a child branch of the production branch in Neon (`pre-<commit>`), set to expire in 7 days. Copy-on-write, ready in about a second, and the rollback target if the migration misbehaves.
2. Deploy with `LEDGERHUB_MIGRATE=1`. The app connects as the owner role, applies migrations and ensures the default plans exist, then serves traffic as `ledgerhub_app` (ADR-004).
3. Every new tenant table ships its RLS policy plus the `ledgerhub_app` grants inside the same migration (the pattern every sprint follows), so a deploy cannot leave a table unprotected.
4. Check `/health` returns `{"status":"ok","db":true}`, then sign in.
5. If the migration fails, the deploy does not serve; restore by pointing the service at the pre-deploy branch (change `LEDGERHUB_DB_HOST`/`LEDGERHUB_DB_PASSWORD` to the branch endpoint) or by rolling back the deploy and fixing forward.

## Seed policy

No demo data. Nothing is created until Ahmed signs up the real company through `/Signup`, which creates the admin user, the chart of accounts from the template and the plan. The staging QA companies and the nile load company never exist in production.

## Backup and restore

What the free tier gives: Neon keeps 6 hours of history (up to 1 GB of changes) and one manual snapshot per project; Render's free instances have an ephemeral filesystem, so the database is the only state.

Plan:
- Manual snapshot of `ledgerhub-prod` taken before go-live and refreshed monthly.
- A branch before every migration (above), deleted after the release is confirmed.
- Open gap: nothing off-site. A nightly logical dump (pg_dump, encrypted) written to Neon Object Storage (5 GB free per project) needs a small story; without it the worst case is losing up to 6 hours of postings. Recommended before real financial data is entered, optional for a pilot.
- Restore drill: repeat the Dec 5 drill (counts on both branches, every journal balances, a company reads back) against the production project before go-live.

## Smoke checklist after the first production deploy

1. `/health` returns ok with db true; `/` renders and the Arabic switch turns the page right to left.
2. Wrong password gives 401; more than ten attempts in a minute gives 429; the correct password signs in.
3. `/Signup` creates the real company; the chart of accounts is there; a manual journal posts and the trial balance ties.
4. A second company cannot see the first company's data (RLS): create a throwaway company, confirm it sees an empty ledger, delete it in /Console.
5. `/Console` opens only for the operator email; a non-operator gets 403.
6. Receipt upload, an expense claim, an asset run and a recurring template post on the real company and appear in the trial balance.
7. Response headers carry HSTS, `X-Frame-Options`, `nosniff`; the session cookie carries `Secure` (after the hardening story below).
8. `/metrics` answers only for an operator.

## Hardening that should land before production

These are small stories, built and proven on staging first:

- **Session cookie over TLS.** Done as LH-146: the app now trusts the proxy's forwarded scheme, so its own view of the scheme is right and the cookie carries `Secure`. Correction to the first draft of this plan: staging already returned a `Secure` cookie before the change (the platform edge appears to rewrite the attribute), so this was hardening, not an open hole.
- **Data protection keys.** Done as LH-147: the key ring lives in a `data_protection_keys` table, so a spin-down or redeploy no longer signs everybody out (proven live on staging by signing in, redeploying and reusing the same cookie).
- **User management (LH-145).** A company can only ever have the one admin user it was created with, so nobody can add a second user, let alone a second approver. Blocks real use by more than one person and blocks segregation of duties.
- LH-143 (form labels on 16 remaining views) and LH-144 (employee add on a fresh company) stay on the backlog; neither blocks go-live, but LH-144 blocks payroll setup until fixed.

## PeopleHub link

Production pairing needs PeopleHub's production endpoint: LedgerHub generates a one-time pairing code (24 h), PeopleHub calls `POST /api/v1/pair`, and the returned key id, API key and signing secret go into the vault on the PeopleHub side. Then: fill `/Integration/Mapping` on the real company, confirm one `payroll.posted` event lands green on `/Integration/Reconciliation`, and let PeopleHub pull `/api/v1/outbox` and `/api/v1/acks`. Contract: `docs/contracts/v1/`, ADR-003. If PeopleHub production is not ready, launch LedgerHub alone: without a pairing the integration endpoints simply have nothing to serve.

## Custom domain (later)

Render free supports custom domains with managed TLS. Point the domain's DNS at Render, add the domain in the service settings, and confirm HTTPS, the cookie flags and the Arabic switch on the real domain. Needs the domain name and DNS access.

## Free-tier limits Ahmed is accepting

- Render free instances are documented as not for production. 750 instance hours per workspace per month, shared with staging; a spun-down service uses none, but if the month's hours run out every free service in the workspace is suspended until the 1st.
- A free service spins down after 15 minutes idle and takes about a minute to wake, with a loading page in between. Fine for a small office ERP, visible to any outside user.
- Neon free: 1 GB storage per project (receipts live in Postgres, so this is the ceiling that will be reached first), 100 CU-hours of compute per month, 6 hours of history, one manual snapshot, no SLA, 1-day metrics.
- No paid monitoring, no WAF, no private networking. The upgrade path is Render Starter (about $7/month per service, always on) and Neon Launch (usage-based) when the pilot outgrows free.

## What stays on staging

Everything under development, the QA seed companies, the nile 100k-invoice load data, load tests, and the LH-143/144/145 work. Production only ever receives a release that passed staging.

## Sequencing

1. Ahmed's decisions (below) and his go.
2. Hardening stories on staging: cookie/HTTPS, data protection keys, LH-145 user management.
3. Backup story if chosen.
4. Create the Neon project and the Render service, set the env vars from the vault, deploy, run the smoke checklist on a throwaway company, then delete the throwaway.
5. Ahmed signs up the real company and enters the opening balances; take the manual snapshot.
6. Pair PeopleHub production when its endpoint is ready.
7. Custom domain when Ahmed picks one.

## Decisions needed

1. Approve the shape above: separate Render service `ledgerhub-prod` and separate Neon project `ledgerhub-prod` in eu-central-1.
2. Which email address(es) become platform operators (`PLATFORM_OPERATORS`).
3. Accept the free-tier limits listed above, including the one-minute cold start and the 1 GB database ceiling, or budget a paid instance for production only.
4. Backup: accept Neon's 6-hour history for the pilot, or build the nightly encrypted dump first. Recommendation: build it first if real financial data goes in from day one.
5. Build the two hardening stories (cookie over TLS, data protection keys) and LH-145 before go-live. Recommendation: yes, all three.
6. PeopleHub production: give the production URL and who holds its credentials, or launch LedgerHub standalone and pair later.
7. Custom domain: name it now or leave it for later.
8. Confirm Ahmed signs up the real company himself through `/Signup` (no seeded admin, no demo data).
9. Give the go for the production deploy when the above are settled. Nothing is created before that.
