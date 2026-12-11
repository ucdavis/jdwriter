using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace server.core.Migrations
{
    /// <inheritdoc />
    public partial class UnionSuccessorDecisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UnionSuccessorDecisions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FromCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ToCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    IsMatch = table.Column<bool>(type: "bit", nullable: false),
                    DecidedByUserId = table.Column<int>(type: "int", nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnionSuccessorDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UnionSuccessorDecisions_AppUsers_DecidedByUserId",
                        column: x => x.DecidedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_UnionSuccessorDecisions_DecidedByUserId",
                table: "UnionSuccessorDecisions",
                column: "DecidedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_UnionSuccessorDecisions_FromCode_ToCode",
                table: "UnionSuccessorDecisions",
                columns: new[] { "FromCode", "ToCode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UnionSuccessorDecisions");
        }
    }
}
