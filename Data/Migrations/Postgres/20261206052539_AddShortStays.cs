using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StayBook.Data.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class AddShortStays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stays_dates",
                table: "stays");

            migrationBuilder.AddColumn<int>(
                name: "duration_hours",
                table: "stays",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "extension_fee_satang",
                table: "stays",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "extension_hours",
                table: "stays",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "short_price_satang",
                table: "stays",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "start_time",
                table: "stays",
                type: "character varying(5)",
                maxLength: 5,
                nullable: true,
                collation: "C");

            migrationBuilder.AddColumn<string>(
                name: "stay_mode",
                table: "stays",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "overnight",
                collation: "C");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stays_dates",
                table: "stays",
                sql: "check_out_date > check_in_date OR (stay_mode = 'short' AND check_out_date = check_in_date)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stays_stay_mode",
                table: "stays",
                sql: "stay_mode IN ('overnight','short')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stays_dates",
                table: "stays");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stays_stay_mode",
                table: "stays");

            migrationBuilder.DropColumn(
                name: "duration_hours",
                table: "stays");

            migrationBuilder.DropColumn(
                name: "extension_fee_satang",
                table: "stays");

            migrationBuilder.DropColumn(
                name: "extension_hours",
                table: "stays");

            migrationBuilder.DropColumn(
                name: "short_price_satang",
                table: "stays");

            migrationBuilder.DropColumn(
                name: "start_time",
                table: "stays");

            migrationBuilder.DropColumn(
                name: "stay_mode",
                table: "stays");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stays_dates",
                table: "stays",
                sql: "check_out_date > check_in_date");
        }
    }
}
