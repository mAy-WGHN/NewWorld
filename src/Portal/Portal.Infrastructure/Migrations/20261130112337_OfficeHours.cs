using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OfficeHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "oh_away",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from = table.Column<DateOnly>(type: "date", nullable: false),
                    to = table.Column<DateOnly>(type: "date", nullable: false),
                    topic_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_oh_away", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "oh_cancelled",
                schema: "portal",
                columns: table => new
                {
                    rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_oh_cancelled", x => new { x.rule_id, x.date });
                });

            migrationBuilder.CreateTable(
                name: "oh_departments",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    role_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_oh_departments", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "oh_requests",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    department_id = table.Column<Guid>(type: "uuid", nullable: false),
                    topic_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slot_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    slot_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requester_id = table.Column<Guid>(type: "uuid", nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    callback_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    confirmed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    team_reminder_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    day_reminder_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_oh_requests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "oh_rules",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    department_id = table.Column<Guid>(type: "uuid", nullable: false),
                    topic_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    slot_minutes = table.Column<int>(type: "integer", nullable: false),
                    frequency = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    interval = table.Column<int>(type: "integer", nullable: false),
                    weekday_mask = table.Column<int>(type: "integer", nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    day = table.Column<int>(type: "integer", nullable: false),
                    nth = table.Column<int>(type: "integer", nullable: false),
                    weekday = table.Column<int>(type: "integer", nullable: false),
                    until = table.Column<DateOnly>(type: "date", nullable: true),
                    count = table.Column<int>(type: "integer", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_oh_rules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "oh_topics",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    department_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_oh_topics", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "oh_topic_persons",
                schema: "portal",
                columns: table => new
                {
                    topic_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_oh_topic_persons", x => new { x.topic_id, x.employee_id });
                    table.ForeignKey(
                        name: "fk_oh_topic_persons_oh_topics_topic_id",
                        column: x => x.topic_id,
                        principalSchema: "portal",
                        principalTable: "oh_topics",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_oh_away_employee_id",
                schema: "portal",
                table: "oh_away",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_oh_departments_name",
                schema: "portal",
                table: "oh_departments",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_oh_requests_department_id_status_slot_start",
                schema: "portal",
                table: "oh_requests",
                columns: new[] { "department_id", "status", "slot_start" });

            migrationBuilder.CreateIndex(
                name: "ix_oh_requests_requester_id_slot_start",
                schema: "portal",
                table: "oh_requests",
                columns: new[] { "requester_id", "slot_start" });

            migrationBuilder.CreateIndex(
                name: "ix_oh_requests_rule_id_slot_start",
                schema: "portal",
                table: "oh_requests",
                columns: new[] { "rule_id", "slot_start" },
                unique: true,
                filter: "status = 'Confirmed'");

            migrationBuilder.CreateIndex(
                name: "ix_oh_rules_department_id_topic_id",
                schema: "portal",
                table: "oh_rules",
                columns: new[] { "department_id", "topic_id" });

            migrationBuilder.CreateIndex(
                name: "ix_oh_topics_department_id_name",
                schema: "portal",
                table: "oh_topics",
                columns: new[] { "department_id", "name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "oh_away",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "oh_cancelled",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "oh_departments",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "oh_requests",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "oh_rules",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "oh_topic_persons",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "oh_topics",
                schema: "portal");
        }
    }
}
