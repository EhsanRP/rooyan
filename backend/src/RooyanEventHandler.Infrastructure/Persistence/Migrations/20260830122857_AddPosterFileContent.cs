using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RooyanEventHandler.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPosterFileContent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "FileContent",
                table: "ReceiptFiles",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PosterFileContent",
                table: "Events",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PosterMimeType",
                table: "Events",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FileContent",
                table: "ReceiptFiles");

            migrationBuilder.DropColumn(
                name: "PosterFileContent",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "PosterMimeType",
                table: "Events");
        }
    }
}
