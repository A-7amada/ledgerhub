# Backup and restore (LH-092)

## What protects the data

- Neon (free plan) stores the project's data encrypted at rest and keeps a continuous history of changes, so a branch can be created from any point inside the plan's history window. On the free plan that window is short (hours, not weeks), so it is not a substitute for a longer-term copy.
- There is no separate nightly dump: a daily encrypted dump would need a second storage service and a scheduled job, and nothing like that exists on the free tier. What we have today is the provider's continuous history plus on-demand branches, and that is what this runbook uses.
- Before any risky migration or data change, take a branch of the production branch first (Branches > Create child branch, from `production`). It is copy-on-write, so it costs almost nothing and is ready in about a second.

## Restore drill, Dec 5, 2026

Goal: prove a restore produces a database with the same data, and that the data still makes sense.

1. Created child branch `restore-drill-2026-12-05` from `production` in the Neon console (project `ledgerhub`). It was created at 07:07:57 and the console set it to expire on Dec 6, 07:07, so a drill branch never lingers.
2. Ran the same counting query on both branches through the console's SQL Editor:

```sql
select 'tenants' as t, count(*) as c from tenants
union all select 'users', count(*) from users
union all select 'sales_invoices', count(*) from sales_invoices
union all select 'journals', count(*) from journals
union all select 'journal_lines', count(*) from journal_lines
order by 1;
```

| Table | production | restore-drill-2026-12-05 |
| --- | --- | --- |
| tenants | 3 | 3 |
| users | 5 | 5 |
| sales_invoices | 100002 | 100002 |
| journals | 28 | 28 |
| journal_lines | 89 | 89 |

3. Smoke test on the restored branch: every journal balances, and a real company reads back with its data.

```sql
select (select count(*) from (select journal_id from journal_lines group by journal_id
                              having sum(debit) <> sum(credit)) x) as unbalanced,
       (select count(*) from sales_invoices
         where tenant_id = (select id from tenants where short_name = 'nile')) as nile_invoices,
       (select status from tenants where short_name = 'nile') as nile_status;
```

Result: `unbalanced 0`, `nile_invoices 100000`, `nile_status 0` (Active). The restore is good.

Note: the console's SQL Editor opens with a demo script loaded; running it by accident created a throwaway `playing_with_neon` table in the drill branch. It does not touch the platform's own tables, and the drill branch is deleted when it expires.

## Restoring for real

1. Branches > Create child branch from the point you want (the console lets you pick a time inside the history window).
2. Point the service at the restored branch: Render > ledgerhub-staging > Environment, set `LEDGERHUB_DB_HOST` to the restored branch's host (Connect > Connection string), save (this rebuilds), then run the checks in `RUNBOOK-DEPLOY.md`.
3. Verify with the two queries above and `GET /health`.
4. Keep the old branch until the restored one has been checked; delete it afterwards.

## What is not covered

- No off-provider copy: if the Neon project itself were lost, there is no second copy. A nightly dump to object storage is the next step if this ever holds real data.
- The restore was verified at the database level. The app was not re-pointed at the restored branch during the drill.

## Nightly logical dump (LH-148)

The app takes its own dump, so the backup does not depend on the provider's history window.

What it does, once every 23 hours (the marker is the platform setting `backup.last_run`, so a restart does not take a second dump the same day):

1. `LogicalBackupService.DumpAsync` writes every table in the public schema with `COPY ... TO STDOUT (FORMAT csv)`, one block per table, framed as `##TABLE <name> <bytes>` followed by exactly that many bytes, and a closing `##END`. The byte count is what makes a field containing a newline safe.
2. `BackupCipher.EncryptAsync` encrypts it with AES-256-GCM in 1 MB chunks, each chunk carrying its own nonce and tag.
3. The encrypted file is uploaded as `backups/ledgerhub-<utc>.dump.enc` to the object-storage bucket.
4. Older objects are deleted so that only the newest `LEDGERHUB_BACKUP_KEEP` (default 7) remain.

Configuration on the Render service (values in the vault, never in the repo). The worker stays off unless all of the first five are set:

| Variable | Meaning |
|---|---|
| `LEDGERHUB_BACKUP_ENDPOINT` | S3-compatible endpoint of the branch, e.g. `https://<branch-id>.storage.<c-id>.<region>.aws.neon.tech` |
| `LEDGERHUB_BACKUP_REGION` | the endpoint's region, e.g. `us-east-2` |
| `LEDGERHUB_BACKUP_KEY_ID` | storage credential token id (`nak_live_...`) |
| `LEDGERHUB_BACKUP_SECRET` | storage credential secret (`nsk_live_...`) |
| `LEDGERHUB_BACKUP_KEY` | base64 of 32 random bytes: the encryption key for the dump. Losing it loses the backups |
| `LEDGERHUB_BACKUP_BUCKET` | bucket name, `ledgerhub-backups` on staging |
| `LEDGERHUB_BACKUP_KEEP` | how many dumps to keep, default 7 |

Where the values come from: Neon console, project `ledgerhub`, branch `production`, Object storage, `Connect` > `.env` tab, after `Reveal credential`. The bucket and the credential are per branch.

Restore: run `LogicalBackupService.RestoreAsync` against a target database that already has the schema (`dotnet ef database update`). It truncates every table and loads the blocks in foreign-key order, so it is a full replacement, not a merge. Restoring into a fresh Neon branch is the safer route: create the branch, point a throwaway service or a local run at it, then restore.
