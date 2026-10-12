using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RooyanEventHandler.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveRegistrationEditRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RegistrationEditRequests");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RegistrationEditRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BotInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NewPayloadJson = table.Column<string>(type: "text", nullable: false),
                    OldPayloadJson = table.Column<string>(type: "text", nullable: false),
                    RegistrationId = table.Column<Guid>(type: "uuid", nullable: false),
                    RejectReason = table.Column<string>(type: "text", nullable: true),
                    RequestedByBotUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedByAdminId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegistrationEditRequests", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationEditRequests_RegistrationId_Status",
                table: "RegistrationEditRequests",
                columns: new[] { "RegistrationId", "Status" });
        }
    }
}
