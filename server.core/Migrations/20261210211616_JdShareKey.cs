using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace server.core.Migrations
{
    /// <inheritdoc />
    public partial class JdShareKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ShareKey",
                table: "AuthoredJds",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuthoredJds_ShareKey",
                table: "AuthoredJds",
                column: "ShareKey",
                unique: true,
                filter: "[ShareKey] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AuthoredJds_ShareKey",
                table: "AuthoredJds");

            migrationBuilder.DropColumn(
                name: "ShareKey",
                table: "AuthoredJds");
        }
    }
}
