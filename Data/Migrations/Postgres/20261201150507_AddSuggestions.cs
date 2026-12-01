using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StayBook.Data.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class AddSuggestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "suggestions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false, defaultValue: "idea", collation: "C"),
                    message = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "new", collation: "C"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_suggestions", x => x.id);
                    table.CheckConstraint("ck_suggestions_kind", "kind IN ('idea','bug')");
                    table.CheckConstraint("ck_suggestions_status", "status IN ('new','read','done')");
                    table.ForeignKey(
                        name: "FK_suggestions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_suggestions_status_created_at",
                table: "suggestions",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_suggestions_user_id",
                table: "suggestions",
                column: "user_id");

            // Like every table (EnableRowLevelSecurity): RLS on, no policies, so Supabase's API roles cannot read it.
            migrationBuilder.Sql("ALTER TABLE \"suggestions\" ENABLE ROW LEVEL SECURITY;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "suggestions");
        }
    }
}
