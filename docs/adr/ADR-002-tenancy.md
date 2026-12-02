# ADR-002 Tenancy
Status: proposed.
Decision: shared database, TenantId on every tenant table, Postgres RLS, app runs as non-owner role. Migrations that need DDL run once under the owner role.
Why: proven in PeopleHub on a Neon test branch. Cheapest isolation that fits free infra.
Consequence: every new table needs the policy; a test lists tenant tables missing it.
