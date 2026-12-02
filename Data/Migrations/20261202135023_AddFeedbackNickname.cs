using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StayBook.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFeedbackNickname : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "nickname",
                table: "feedbacks",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "nickname",
                table: "feedbacks");
        }
    }
}
