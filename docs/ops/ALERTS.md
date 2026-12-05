# Alerts and what to do (LH-093)

Metrics come from `GET /metrics` in Prometheus text format. The endpoint is a platform-operator action: sign in as an operator and fetch it, or scrape it from a monitor with that session. What it exposes:

- `ledgerhub_jobs{status="Pending"}` queued work; `status="Done"` completed; `status="DeadLetter"` work that gave up after its attempts.
- `ledgerhub_outbox_events{window="all"|"24h"}` the outbox the integrations read.
- `ledgerhub_companies{state="..."}` companies by subscription state.
- `ledgerhub_uptime_seconds` how long this instance has been up.

## Watch these

| Signal | Threshold | Why it matters | What to do |
| --- | --- | --- | --- |
| `ledgerhub_jobs{status="DeadLetter"}` | any increase | A job gave up: an approval reminder, a payroll posting or a webhook handler did not finish | Open /Jobs, read the last error, fix the cause, then re-queue the job |
| `ledgerhub_jobs{status="Pending"}` | more than 50 for over 10 minutes | The worker is not keeping up or has stopped | Check the instance is up (`/health`), then the logs for `JobWorker` errors |
| `ledgerhub_outbox_events{window="24h"}` | 0 for a full working day on a busy company | Events are not being written, so integrations will miss them | Check the last write path (payroll, invoices) and the logs |
| `ledgerhub_companies{state="Suspended"}` | sudden jump | Many companies hit a failed payment or an ended trial at once | Look at /Console/Billing and the platform invoices |
| HTTP 5xx rate | above 1% of requests for 5 minutes | Something is broken for users | Check the Render logs, then the last deploy; roll back with Manual Deploy if it started with a deploy |
| `ledgerhub_uptime_seconds` | resets often | The free instance is restarting (sleep, OOM or crash) | Expected on the free tier when idle; if it restarts under load, check the memory limit |
| Database size | above 80% of the free Neon limit | Writes start failing | Archive old companies, prune audit rows past retention |

## Where the numbers are

- Jobs and dead letters: `/Jobs` inside a company.
- Platform-wide view: `/Console` (companies and lifecycle) and `/Console/Billing` (usage and money).
- Instance logs: Render dashboard, service `ledgerhub-staging`, Logs.
- Health: `GET /health` returns `{"status":"ok","db":true}`.

## Not covered yet

There is no automatic alerting: nothing pages anyone today. This document is the list to wire into a monitor once one exists (the free tier has no alerting).
