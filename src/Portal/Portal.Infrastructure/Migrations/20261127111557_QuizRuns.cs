using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class QuizRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "quiz_assignments",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    assigned_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    scope_segment_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quiz_assignments", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "quiz_runs",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quiz_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "quiz_run_questions",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    segment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    question_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    grade = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quiz_run_questions", x => x.id);
                    table.ForeignKey(
                        name: "fk_quiz_run_questions_quiz_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "portal",
                        principalTable: "quiz_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "quiz_run_segments",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    segment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    segment_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    asked = table.Column<int>(type: "integer", nullable: false),
                    threshold = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quiz_run_segments", x => x.id);
                    table.ForeignKey(
                        name: "fk_quiz_run_segments_quiz_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "portal",
                        principalTable: "quiz_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "quiz_run_options",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_question_id = table.Column<Guid>(type: "uuid", nullable: false),
                    option_id = table.Column<Guid>(type: "uuid", nullable: false),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    is_correct = table.Column<bool>(type: "boolean", nullable: false),
                    is_selected = table.Column<bool>(type: "boolean", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quiz_run_options", x => x.id);
                    table.ForeignKey(
                        name: "fk_quiz_run_options_quiz_run_questions_run_question_id",
                        column: x => x.run_question_id,
                        principalSchema: "portal",
                        principalTable: "quiz_run_questions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_quiz_assignments_employee_id_state",
                schema: "portal",
                table: "quiz_assignments",
                columns: new[] { "employee_id", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_quiz_run_options_run_question_id",
                schema: "portal",
                table: "quiz_run_options",
                column: "run_question_id");

            migrationBuilder.CreateIndex(
                name: "ix_quiz_run_questions_question_id",
                schema: "portal",
                table: "quiz_run_questions",
                column: "question_id");

            migrationBuilder.CreateIndex(
                name: "ix_quiz_run_questions_run_id",
                schema: "portal",
                table: "quiz_run_questions",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_quiz_run_segments_run_id",
                schema: "portal",
                table: "quiz_run_segments",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_quiz_runs_assignment_id",
                schema: "portal",
                table: "quiz_runs",
                column: "assignment_id");

            migrationBuilder.CreateIndex(
                name: "ix_quiz_runs_employee_id_started_at",
                schema: "portal",
                table: "quiz_runs",
                columns: new[] { "employee_id", "started_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "quiz_assignments",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "quiz_run_options",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "quiz_run_segments",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "quiz_run_questions",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "quiz_runs",
                schema: "portal");
        }
    }
}
