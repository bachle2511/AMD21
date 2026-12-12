using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PollSurvey.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPollOptionImageUrl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ImageUrl",
                schema: "dbo",
                table: "PollOptions",
                type: "nvarchar(2048)",
                maxLength: 2048,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ImageUrl",
                schema: "dbo",
                table: "PollOptions");
        }
    }
}
