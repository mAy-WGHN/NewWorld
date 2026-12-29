using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LogbookRatingScaleTurned : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The rating now counts 1 = very good to 5 = very bad: the figures kept for reports that are already deleted are turned with it.
            migrationBuilder.Sql("UPDATE portal.logbook_week_stats SET rating = 6 - rating WHERE rating IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE portal.logbook_week_stats SET rating = 6 - rating WHERE rating IS NOT NULL;");
        }
    }
}
