using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Events.Data.Migrations
{
    /// <inheritdoc />
    public partial class SubmissionVenueText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "NewVenueAddress",
                table: "EventSubmissions",
                newName: "VenueText");

            // Keeps the typed venue of existing submissions: "name, address" in the one text field.
            migrationBuilder.Sql(
                "UPDATE EventSubmissions SET VenueText = LEFT(CONCAT_WS(', ', NewVenueName, VenueText), 300) " +
                "WHERE NewVenueName IS NOT NULL OR VenueText IS NOT NULL");

            migrationBuilder.DropColumn(
                name: "NewVenueName",
                table: "EventSubmissions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "VenueText",
                table: "EventSubmissions",
                newName: "NewVenueAddress");

            migrationBuilder.AddColumn<string>(
                name: "NewVenueName",
                table: "EventSubmissions",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }
    }
}
