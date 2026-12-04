using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Sprint10PayrollPostings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "payroll_postings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<string>(type: "text", nullable: false),
                    calc_version = table.Column<int>(type: "integer", nullable: false),
                    period = table.Column<string>(type: "text", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    net_payable = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    superseded = table.Column<bool>(type: "boolean", nullable: false),
                    posted_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payroll_postings", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payroll_postings_tenant_id_run_id_calc_version",
                table: "payroll_postings",
                columns: new[] { "tenant_id", "run_id", "calc_version" },
                unique: true);
            migrationBuilder.Sql(@"
ALTER TABLE payroll_postings ENABLE ROW LEVEL SECURITY;
ALTER TABLE payroll_postings FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON payroll_postings USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON payroll_postings TO ledgerhub_app;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payroll_postings");
        }
    }
}
