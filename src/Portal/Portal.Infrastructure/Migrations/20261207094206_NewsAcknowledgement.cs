using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class NewsAcknowledgement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "acknowledged_at",
                schema: "portal",
                table: "news_reads",
                type: "timestamp with time zone",
                nullable: true);

            // Before this column "Verstanden" only set the read mark: for important posts every existing read counts as confirmed (the two cannot be told apart).
            migrationBuilder.Sql("UPDATE portal.news_reads r SET acknowledged_at = r.read_at FROM portal.news_posts p WHERE p.id = r.post_id AND p.important;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "acknowledged_at",
                schema: "portal",
                table: "news_reads");
        }
    }
}
