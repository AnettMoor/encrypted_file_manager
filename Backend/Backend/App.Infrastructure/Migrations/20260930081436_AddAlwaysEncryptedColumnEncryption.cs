using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Infrastructure.Migrations
{
    /// <summary>
    /// Marks the introduction of client-side column encryption (Always Encrypted pattern).
    ///
    /// No DDL changes are required because the affected columns are already stored as
    /// <c>text</c> in PostgreSQL.  From this migration forward, the application writes
    /// AES-256-GCM ciphertext (Base64-encoded) instead of plaintext into the following
    /// columns:
    ///
    ///   AuditLog     — IpAddress, Action, Details, BeforeAction, AfterAction
    ///   LoginAttempt — IpAddress, OutCome, ErrorMessage
    ///   AppUser      — Email, NormalizedEmail, UserName, NormalizedUserName
    ///
    /// The Column Master Key (CMK) is stored outside the database (appsettings /
    /// environment variable / key vault) under <c>Encryption:ColumnMasterKey</c>.
    /// The database server never has access to the CMK, so it never sees plaintext:
    ///   • data is encrypted before it leaves the application process,
    ///   • it travels encrypted over the network,
    ///   • it is stored encrypted in server memory and on disk.
    ///
    /// Existing rows written before this migration contain plaintext and must be
    /// re-encrypted with a data-migration script before the application is deployed
    /// with column encryption enabled.
    /// </summary>
    public partial class AddAlwaysEncryptedColumnEncryption : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // No DDL changes — ValueConverter operates entirely in the application layer.
            // The column type remains 'text'; only the content format changes
            // (plaintext → Base64-encoded AES-256-GCM ciphertext).
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back this migration requires re-writing all encrypted column values
            // back to plaintext using the Column Master Key before downgrading the application.
        }
    }
}
