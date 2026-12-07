using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StoreRegisters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "register_id",
                schema: "portal",
                table: "money_counts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "register_id",
                schema: "portal",
                table: "change_counts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                schema: "portal",
                table: "cash_registers",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "kind",
                schema: "portal",
                table: "cash_registers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Register");

            migrationBuilder.CreateIndex(
                name: "ix_money_counts_register_id_day_counted_at",
                schema: "portal",
                table: "money_counts",
                columns: new[] { "register_id", "day", "counted_at" });

            migrationBuilder.CreateIndex(
                name: "ix_change_counts_register_id_day_counted_at",
                schema: "portal",
                table: "change_counts",
                columns: new[] { "register_id", "day", "counted_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_money_counts_register_id_day_counted_at",
                schema: "portal",
                table: "money_counts");

            migrationBuilder.DropIndex(
                name: "ix_change_counts_register_id_day_counted_at",
                schema: "portal",
                table: "change_counts");

            migrationBuilder.DropColumn(
                name: "register_id",
                schema: "portal",
                table: "money_counts");

            migrationBuilder.DropColumn(
                name: "register_id",
                schema: "portal",
                table: "change_counts");

            migrationBuilder.DropColumn(
                name: "is_active",
                schema: "portal",
                table: "cash_registers");

            migrationBuilder.DropColumn(
                name: "kind",
                schema: "portal",
                table: "cash_registers");
        }
    }
}
