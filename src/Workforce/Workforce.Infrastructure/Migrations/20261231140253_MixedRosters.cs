using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Workforce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MixedRosters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "mixed_rosters",
                schema: "workforce",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    name_key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mixed_rosters", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "mixed_roster_members",
                schema: "workforce",
                columns: table => new
                {
                    mixed_roster_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mixed_roster_members", x => new { x.mixed_roster_id, x.employee_id });
                    table.ForeignKey(
                        name: "fk_mixed_roster_members_mixed_rosters_mixed_roster_id",
                        column: x => x.mixed_roster_id,
                        principalSchema: "workforce",
                        principalTable: "mixed_rosters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_mixed_roster_members_employee_id",
                schema: "workforce",
                table: "mixed_roster_members",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_mixed_rosters_name_key",
                schema: "workforce",
                table: "mixed_rosters",
                column: "name_key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mixed_roster_members",
                schema: "workforce");

            migrationBuilder.DropTable(
                name: "mixed_rosters",
                schema: "workforce");
        }
    }
}
