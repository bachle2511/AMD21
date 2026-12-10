using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PollSurvey.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPollExpiryIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Polls_PendingExpiry",
                schema: "dbo",
                table: "Polls",
                columns: new[] { "ExpiresAtUtc", "Id" },
                filter: "[ExpiresAtUtc] IS NOT NULL AND [ClosedAtUtc] IS NULL")
                .Annotation("SqlServer:Include", new[] { "ClosedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Polls_PendingExpiry",
                schema: "dbo",
                table: "Polls");
        }
    }
}
