# Deploy runbook (staging)
Live staging: https://ledgerhub-staging.onrender.com (Render free Docker web service, service id srv-dc84uemk1f9s73ame580, Frankfurt). Free instances sleep when idle, so the first request after a pause is slow.
Database: Neon project "ledgerhub" (free, AWS us-east-2), default branch, database neondb. Local dev uses a local PostgreSQL 16 (see RUNBOOK-LOCAL.md), so dev and staging are separate databases.
Settings (Render environment, none are in the repo): LEDGERHUB_DB_HOST, LEDGERHUB_DB_USER, LEDGERHUB_DB_NAME, LEDGERHUB_DB_PASSWORD (secret), LEDGERHUB_MIGRATE=1 (apply migrations at start), LEDGERHUB_SEED_COMPANY and LEDGERHUB_SEED_PASSWORD (create one demo company once, if missing). Optional: RateLimit__LoginPerMinute.
Deploy: Render does not auto-deploy a repo added as a public URL. After a push, use Manual Deploy > Deploy latest commit in the Render dashboard, or save an environment change (it rebuilds).
Check after deploy: GET /health returns {"status":"ok","db":true}; GET / renders; POST /Account/Login with a wrong password returns 401; more than the rate limit within a minute returns 429.
Rotate: change the Neon password in Neon, then update LEDGERHUB_DB_PASSWORD in Render and redeploy.
