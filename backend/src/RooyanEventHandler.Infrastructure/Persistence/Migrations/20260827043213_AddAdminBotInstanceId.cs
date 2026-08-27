using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RooyanEventHandler.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdminBotInstanceId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AdminBotInstanceId",
                table: "BotInstances",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_BotInstances_AdminBotInstanceId",
                table: "BotInstances",
                column: "AdminBotInstanceId");

            migrationBuilder.AddForeignKey(
                name: "FK_BotInstances_BotInstances_AdminBotInstanceId",
                table: "BotInstances",
                column: "AdminBotInstanceId",
                principalTable: "BotInstances",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BotInstances_BotInstances_AdminBotInstanceId",
                table: "BotInstances");

            migrationBuilder.DropIndex(
                name: "IX_BotInstances_AdminBotInstanceId",
                table: "BotInstances");

            migrationBuilder.DropColumn(
                name: "AdminBotInstanceId",
                table: "BotInstances");
        }
    }
}
