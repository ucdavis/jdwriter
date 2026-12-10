using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace server.core.Migrations
{
    /// <inheritdoc />
    public partial class DepartmentTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DepartmentTemplateId",
                table: "AuthoredJds",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DepartmentTemplates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClassProfileId = table.Column<int>(type: "int", nullable: false),
                    BusinessUnit = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Department = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    JdCount = table.Column<int>(type: "int", nullable: false),
                    EnvelopeJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EnvelopeSource = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DepartmentTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DepartmentTemplates_ClassProfiles_ClassProfileId",
                        column: x => x.ClassProfileId,
                        principalTable: "ClassProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuthoredJds_DepartmentTemplateId",
                table: "AuthoredJds",
                column: "DepartmentTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentTemplates_ClassProfileId_BusinessUnit_Department",
                table: "DepartmentTemplates",
                columns: new[] { "ClassProfileId", "BusinessUnit", "Department" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AuthoredJds_DepartmentTemplates_DepartmentTemplateId",
                table: "AuthoredJds",
                column: "DepartmentTemplateId",
                principalTable: "DepartmentTemplates",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AuthoredJds_DepartmentTemplates_DepartmentTemplateId",
                table: "AuthoredJds");

            migrationBuilder.DropTable(
                name: "DepartmentTemplates");

            migrationBuilder.DropIndex(
                name: "IX_AuthoredJds_DepartmentTemplateId",
                table: "AuthoredJds");

            migrationBuilder.DropColumn(
                name: "DepartmentTemplateId",
                table: "AuthoredJds");
        }
    }
}
