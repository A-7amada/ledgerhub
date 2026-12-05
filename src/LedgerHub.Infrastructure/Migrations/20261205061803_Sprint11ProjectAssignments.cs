using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Sprint11ProjectAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "project_id",
                table: "journal_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "project_assignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: true),
                    share_pct = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_assignments", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_project_assignments_tenant_id_employee_id_project_id_from_d",
                table: "project_assignments",
                columns: new[] { "tenant_id", "employee_id", "project_id", "from_date" },
                unique: true);
        
            // RLS on every tenant-owned table (ADR-002), then the app role's grants.
            migrationBuilder.Sql(@"
DO $$ DECLARE t text; BEGIN
  FOREACH t IN ARRAY ARRAY['project_assignments'] LOOP
    EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
    EXECUTE format('ALTER TABLE %I FORCE ROW LEVEL SECURITY', t);
    EXECUTE format($q$CREATE POLICY tenant_isolation ON %I USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)$q$, t);
  END LOOP;
END $$;
GRANT SELECT, INSERT, UPDATE, DELETE ON project_assignments TO ledgerhub_app;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "project_assignments");

            migrationBuilder.DropColumn(
                name: "project_id",
                table: "journal_lines");
        }
    }
}
