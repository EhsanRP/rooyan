using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RooyanEventHandler.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveUnusedBroadcastAndReceiptColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Sha256",
                table: "ReceiptFiles");

            migrationBuilder.DropColumn(
                name: "StorageObjectKey",
                table: "ReceiptFiles");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                table: "Broadcasts");

            migrationBuilder.DropColumn(
                name: "PreviewPayloadJson",
                table: "Broadcasts");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Sha256",
                table: "ReceiptFiles",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StorageObjectKey",
                table: "ReceiptFiles",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                table: "Broadcasts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviewPayloadJson",
                table: "Broadcasts",
                type: "text",
                nullable: true);
        }
    }
}
