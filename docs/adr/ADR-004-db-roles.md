# ADR-004 Database roles and tenant context
Status: accepted (implements ADR-002, no change of direction).
Decision: tenant-owned tables have RLS enabled and forced. The web app connects, then runs `SET ROLE ledgerhub_app` (non-owner) and `set_config('app.tenant_id', ...)` on every opened connection. Tenant and user come from the signed-in cookie. `ledgerhub_app` has no UPDATE or DELETE on audit_entries. Platform operations (create company, suspend, plans, migrations) use the owner role, still with an explicit tenant id for tenant rows.
Why: RLS is not applied to table owners without FORCE, and owner can bypass grants. A single connection string keeps free-tier setup simple.
Consequences: the login user must be a member of ledgerhub_app (the migration grants it to the current user). Tests run as ledgerhub_app. Revisit with a separate login role for the web when moving off free tier.
