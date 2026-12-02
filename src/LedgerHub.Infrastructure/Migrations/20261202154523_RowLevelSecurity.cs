using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RowLevelSecurity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ADR-002: non-owner app role + RLS on every tenant-owned table.
            migrationBuilder.Sql(@"
DO $$ BEGIN
  -- Roles are cluster-wide: tolerate a concurrent migration creating it first.
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'ledgerhub_app') THEN
    BEGIN
      CREATE ROLE ledgerhub_app NOLOGIN;
    EXCEPTION WHEN duplicate_object OR unique_violation THEN
      NULL;
    END;
  END IF;
END $$;
GRANT USAGE ON SCHEMA public TO ledgerhub_app;
GRANT ledgerhub_app TO CURRENT_USER;
ALTER TABLE cost_centres ENABLE ROW LEVEL SECURITY;
ALTER TABLE cost_centres FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON cost_centres
  USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
  WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON cost_centres TO ledgerhub_app;
GRANT SELECT ON tenants TO ledgerhub_app;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP POLICY IF EXISTS tenant_isolation ON cost_centres; ALTER TABLE cost_centres DISABLE ROW LEVEL SECURITY;");
        }
    }
}
