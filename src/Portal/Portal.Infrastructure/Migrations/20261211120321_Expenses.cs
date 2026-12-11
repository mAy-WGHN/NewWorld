using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Expenses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "expense_entries",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    currency_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_expense_entries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "expense_options",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_expense_options", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_expense_entries_employee_id_date",
                schema: "portal",
                table: "expense_entries",
                columns: new[] { "employee_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_expense_options_kind_sort_order",
                schema: "portal",
                table: "expense_options",
                columns: new[] { "kind", "sort_order" });

            // the home currency is there from the start; the Head Office adds the others (and the kinds of expense) under Verwalten
            migrationBuilder.InsertData(
                schema: "portal",
                table: "expense_options",
                columns: new[] { "id", "kind", "name", "is_active", "sort_order" },
                values: new object[] { new Guid("0193a8c0-0000-7000-8000-000000000001"), "Currency", "EUR", true, 1 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "expense_entries",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "expense_options",
                schema: "portal");
        }
    }
}
