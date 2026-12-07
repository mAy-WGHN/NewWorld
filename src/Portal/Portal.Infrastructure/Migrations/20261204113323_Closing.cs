using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Closing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "closing_modules",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    embedded_key = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_closing_modules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "closing_runs",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_by = table.Column<Guid>(type: "uuid", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    snapshot_json = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_closing_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "closing_module_items",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    module_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    hint = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_closing_module_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_closing_module_items_closing_modules_module_id",
                        column: x => x.module_id,
                        principalSchema: "portal",
                        principalTable: "closing_modules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "closing_store_modules",
                schema: "portal",
                columns: table => new
                {
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    module_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_closing_store_modules", x => new { x.store_id, x.module_id });
                    table.ForeignKey(
                        name: "fk_closing_store_modules_closing_modules_module_id",
                        column: x => x.module_id,
                        principalSchema: "portal",
                        principalTable: "closing_modules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "closing_run_checks",
                schema: "portal",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    checked_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_closing_run_checks", x => new { x.run_id, x.item_id });
                    table.ForeignKey(
                        name: "fk_closing_run_checks_closing_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "portal",
                        principalTable: "closing_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_closing_module_items_module_id",
                schema: "portal",
                table: "closing_module_items",
                column: "module_id");

            migrationBuilder.CreateIndex(
                name: "ix_closing_runs_store_id_day",
                schema: "portal",
                table: "closing_runs",
                columns: new[] { "store_id", "day" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_closing_store_modules_module_id",
                schema: "portal",
                table: "closing_store_modules",
                column: "module_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "closing_module_items",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "closing_run_checks",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "closing_store_modules",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "closing_runs",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "closing_modules",
                schema: "portal");
        }
    }
}
