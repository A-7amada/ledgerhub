using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Sprint8Subscription : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "archived_utc",
                table: "tenants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "past_due_since_utc",
                table: "tenants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "trial_ends_utc",
                table: "tenants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "platform_settings",
                columns: table => new
                {
                    key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    value = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_platform_settings", x => x.key);
                });

            // Platform policy is read by the app role and written only through the platform connection.
            migrationBuilder.Sql("GRANT SELECT ON platform_settings TO ledgerhub_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "platform_settings");

            migrationBuilder.DropColumn(
                name: "archived_utc",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "past_due_since_utc",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "trial_ends_utc",
                table: "tenants");
        }
    }
}
