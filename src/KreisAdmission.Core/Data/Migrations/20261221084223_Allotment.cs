using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KreisAdmission.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class Allotment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "District",
                table: "Rounds",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "Rounds",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "KeaStudentId",
                table: "Allotments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OptionCount",
                table: "Allotments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OptionNo",
                table: "Allotments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Rank",
                table: "Allotments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "WantsUpgrade",
                table: "Allotments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "KeaStudents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Year = table.Column<string>(type: "nvarchar(9)", maxLength: 9, nullable: false),
                    ApplicationNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Rank = table.Column<int>(type: "int", nullable: false),
                    Marks = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Gender = table.Column<string>(type: "nvarchar(1)", nullable: false),
                    DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                    Category = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    ScInternal = table.Column<string>(type: "nvarchar(1)", maxLength: 1, nullable: true),
                    SpecialClaim = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: true),
                    District = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Taluk = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ParentMobile = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: true),
                    Options = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    LastReason = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    ImportedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KeaStudents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Allotments_KeaStudentId",
                table: "Allotments",
                column: "KeaStudentId");

            migrationBuilder.CreateIndex(
                name: "IX_KeaStudents_Year_ApplicationNo",
                table: "KeaStudents",
                columns: new[] { "Year", "ApplicationNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KeaStudents_Year_District",
                table: "KeaStudents",
                columns: new[] { "Year", "District" });

            migrationBuilder.CreateIndex(
                name: "IX_KeaStudents_Year_Rank",
                table: "KeaStudents",
                columns: new[] { "Year", "Rank" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Allotments_KeaStudents_KeaStudentId",
                table: "Allotments",
                column: "KeaStudentId",
                principalTable: "KeaStudents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Allotments_KeaStudents_KeaStudentId",
                table: "Allotments");

            migrationBuilder.DropTable(
                name: "KeaStudents");

            migrationBuilder.DropIndex(
                name: "IX_Allotments_KeaStudentId",
                table: "Allotments");

            migrationBuilder.DropColumn(
                name: "District",
                table: "Rounds");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Rounds");

            migrationBuilder.DropColumn(
                name: "KeaStudentId",
                table: "Allotments");

            migrationBuilder.DropColumn(
                name: "OptionCount",
                table: "Allotments");

            migrationBuilder.DropColumn(
                name: "OptionNo",
                table: "Allotments");

            migrationBuilder.DropColumn(
                name: "Rank",
                table: "Allotments");

            migrationBuilder.DropColumn(
                name: "WantsUpgrade",
                table: "Allotments");
        }
    }
}
