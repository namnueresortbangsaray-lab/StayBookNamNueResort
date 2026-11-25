using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StayBook.Data.Migrations.Postgres
{
    /// <summary>
    /// Turns on row level security, with no policies, on every table, as the v1 PostgreSQL schema did. The app connects
    /// as the table owner (postgres), which RLS does not restrict; Supabase's Data API roles (anon, authenticated) see
    /// and change nothing, so the publishable API key cannot read guests, bookings or password hashes.
    /// A new table needs the same statement in its migration.
    /// </summary>
    public partial class EnableRowLevelSecurity : Migration
    {
        private static readonly string[] Tables =
        [
            "users", "rooms", "room_zones", "room_types", "guests", "stays", "checkout_inspections", "feedbacks",
            "attachments", "stay_id_photos", "audit_logs", "__EFMigrationsHistory",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
            {
                migrationBuilder.Sql($"ALTER TABLE \"{table}\" ENABLE ROW LEVEL SECURITY;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
            {
                migrationBuilder.Sql($"ALTER TABLE \"{table}\" DISABLE ROW LEVEL SECURITY;");
            }
        }
    }
}
