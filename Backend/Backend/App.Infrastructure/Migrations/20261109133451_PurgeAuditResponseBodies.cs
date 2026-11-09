using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PurgeAuditResponseBodies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // AfterAction used to hold API response bodies, which include decrypted filenames.
            // Every non-null value came from a response body, so clear the column entirely.
            migrationBuilder.Sql("UPDATE \"AuditLogs\" SET \"AfterAction\" = NULL WHERE \"AfterAction\" IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Purged data cannot be restored.
        }
    }
}
