using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Trainings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "training_assignments",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    course_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    assigned_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    read_version = table.Column<int>(type: "integer", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_training_assignments", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "training_courses",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    owner_role = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    questions_per_run = table.Column<int>(type: "integer", nullable: false),
                    pass_threshold = table.Column<int>(type: "integer", nullable: false),
                    refresh_months = table.Column<int>(type: "integer", nullable: false),
                    due_days = table.Column<int>(type: "integer", nullable: false),
                    assign_on_hire = table.Column<bool>(type: "boolean", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    document_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    document_length = table.Column<long>(type: "bigint", nullable: true),
                    document_version = table.Column<int>(type: "integer", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_training_courses", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "training_questions",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    course_id = table.Column<Guid>(type: "uuid", nullable: false),
                    text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    changed_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_training_questions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "training_reminders",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<int>(type: "integer", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_training_reminders", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "training_runs",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    course_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    asked = table.Column<int>(type: "integer", nullable: false),
                    threshold = table.Column<int>(type: "integer", nullable: false),
                    correct = table.Column<int>(type: "integer", nullable: true),
                    passed = table.Column<bool>(type: "boolean", nullable: true),
                    snapshot = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_training_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "training_options",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    question_id = table.Column<Guid>(type: "uuid", nullable: false),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    is_correct = table.Column<bool>(type: "boolean", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_training_options", x => x.id);
                    table.ForeignKey(
                        name: "fk_training_options_training_questions_question_id",
                        column: x => x.question_id,
                        principalSchema: "portal",
                        principalTable: "training_questions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_training_assignments_course_id_employee_id",
                schema: "portal",
                table: "training_assignments",
                columns: new[] { "course_id", "employee_id" });

            migrationBuilder.CreateIndex(
                name: "ix_training_assignments_employee_id",
                schema: "portal",
                table: "training_assignments",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_training_courses_name",
                schema: "portal",
                table: "training_courses",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_training_courses_owner_role",
                schema: "portal",
                table: "training_courses",
                column: "owner_role");

            migrationBuilder.CreateIndex(
                name: "ix_training_options_question_id",
                schema: "portal",
                table: "training_options",
                column: "question_id");

            migrationBuilder.CreateIndex(
                name: "ix_training_questions_course_id",
                schema: "portal",
                table: "training_questions",
                column: "course_id");

            migrationBuilder.CreateIndex(
                name: "ix_training_reminders_assignment_id",
                schema: "portal",
                table: "training_reminders",
                column: "assignment_id");

            migrationBuilder.CreateIndex(
                name: "ix_training_runs_assignment_id",
                schema: "portal",
                table: "training_runs",
                column: "assignment_id");

            migrationBuilder.CreateIndex(
                name: "ix_training_runs_employee_id_course_id",
                schema: "portal",
                table: "training_runs",
                columns: new[] { "employee_id", "course_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "training_assignments",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "training_courses",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "training_options",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "training_reminders",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "training_runs",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "training_questions",
                schema: "portal");
        }
    }
}
