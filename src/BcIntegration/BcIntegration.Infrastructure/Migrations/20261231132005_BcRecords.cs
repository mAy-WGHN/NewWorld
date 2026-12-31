using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BcIntegration.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BcRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bc_records",
                schema: "bc_integration",
                columns: table => new
                {
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    bc_system_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    personnel_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    data = table.Column<string>(type: "jsonb", nullable: false),
                    last_modified = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bc_records", x => new { x.kind, x.bc_system_id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_bc_records_personnel_number",
                schema: "bc_integration",
                table: "bc_records",
                column: "personnel_number");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bc_records",
                schema: "bc_integration");
        }
    }
}
