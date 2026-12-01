using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ChangeCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "change_counts",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    counted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    counted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    rolls_json = table.Column<string>(type: "jsonb", nullable: false),
                    other_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    previous_id = table.Column<Guid>(type: "uuid", nullable: true),
                    has_difference = table.Column<bool>(type: "boolean", nullable: false),
                    differences_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_change_counts", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_change_counts_store_id_day_counted_at",
                schema: "portal",
                table: "change_counts",
                columns: new[] { "store_id", "day", "counted_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "change_counts",
                schema: "portal");
        }
    }
}
