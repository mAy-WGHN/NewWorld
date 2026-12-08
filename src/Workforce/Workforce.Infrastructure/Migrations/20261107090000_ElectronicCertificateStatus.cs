using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Workforce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ElectronicCertificateStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // No schema change: the status is stored as text. Sick notes that were already marked as eAU wait for HR's check from now on.
            migrationBuilder.Sql(
                "UPDATE workforce.absences SET certificate_status = 'ElectronicPending' WHERE electronic_certificate AND certificate_status = 'Missing';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE workforce.absences SET certificate_status = 'Missing' WHERE certificate_status IN ('ElectronicPending', 'ElectronicVerified');");
        }
    }
}
