using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RooyanEventHandler.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class @fixed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TelegramFileId",
                table: "ReceiptFiles");

            migrationBuilder.DropColumn(
                name: "PosterFileContent",
                table: "Events");

            migrationBuilder.RenameColumn(
                name: "PosterMimeType",
                table: "Events",
                newName: "PosterClientFileId");

            migrationBuilder.RenameColumn(
                name: "PosterFileId",
                table: "Events",
                newName: "PosterAdminFileId");

            migrationBuilder.AddColumn<string>(
                name: "AdminFileId",
                table: "ReceiptFiles",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClientFileId",
                table: "ReceiptFiles",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AdminFileId",
                table: "ReceiptFiles");

            migrationBuilder.DropColumn(
                name: "ClientFileId",
                table: "ReceiptFiles");

            migrationBuilder.RenameColumn(
                name: "PosterClientFileId",
                table: "Events",
                newName: "PosterMimeType");

            migrationBuilder.RenameColumn(
                name: "PosterAdminFileId",
                table: "Events",
                newName: "PosterFileId");

            migrationBuilder.AddColumn<string>(
                name: "TelegramFileId",
                table: "ReceiptFiles",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<byte[]>(
                name: "PosterFileContent",
                table: "Events",
                type: "bytea",
                nullable: true);
        }
    }
}
