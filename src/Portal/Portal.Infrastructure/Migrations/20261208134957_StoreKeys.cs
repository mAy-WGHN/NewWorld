using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StoreKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "store_key_transfers",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key_id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    responded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    responded_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_store_key_transfers", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "store_keys",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    holder_id = table.Column<Guid>(type: "uuid", nullable: true),
                    holder_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_store_keys", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_store_key_transfers_key_id",
                schema: "portal",
                table: "store_key_transfers",
                column: "key_id",
                unique: true,
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ix_store_key_transfers_key_id_requested_at",
                schema: "portal",
                table: "store_key_transfers",
                columns: new[] { "key_id", "requested_at" });

            migrationBuilder.CreateIndex(
                name: "ix_store_key_transfers_to_id",
                schema: "portal",
                table: "store_key_transfers",
                column: "to_id");

            migrationBuilder.CreateIndex(
                name: "ix_store_keys_holder_id",
                schema: "portal",
                table: "store_keys",
                column: "holder_id");

            migrationBuilder.CreateIndex(
                name: "ix_store_keys_store_id_name",
                schema: "portal",
                table: "store_keys",
                columns: new[] { "store_id", "name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "store_key_transfers",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "store_keys",
                schema: "portal");
        }
    }
}
