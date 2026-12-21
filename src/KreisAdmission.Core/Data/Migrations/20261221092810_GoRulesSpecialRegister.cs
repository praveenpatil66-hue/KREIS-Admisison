using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KreisAdmission.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class GoRulesSpecialRegister : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_KeaStudents_Year_Rank",
                table: "KeaStudents");

            migrationBuilder.AddColumn<string>(
                name: "ExtraReason",
                table: "Seats",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsExtra",
                table: "Seats",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "OriginalCategory",
                table: "Seats",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "OriginalGender",
                table: "Seats",
                type: "nvarchar(1)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "OriginalScInternal",
                table: "Seats",
                type: "nvarchar(1)",
                maxLength: 1,
                nullable: true);

            // Seats loaded before this change keep their tag as their original seat-matrix tag.
            migrationBuilder.Sql("UPDATE Seats SET OriginalCategory = Category, OriginalScInternal = ScInternal, OriginalGender = Gender;");

            migrationBuilder.AlterColumn<string>(
                name: "SpecialClaim",
                table: "KeaStudents",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(3)",
                oldMaxLength: 3,
                oldNullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SpecialApplicationId",
                table: "Allotments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SpecialApplications",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Year = table.Column<string>(type: "nvarchar(9)", maxLength: 9, nullable: false),
                    ApplicationNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Gender = table.Column<string>(type: "nvarchar(1)", nullable: false),
                    DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                    Category = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    ScInternal = table.Column<string>(type: "nvarchar(1)", maxLength: 1, nullable: true),
                    Claims = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    District = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Taluk = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ParentMobile = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: true),
                    Options = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    KeaApplicationNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    DocumentsVerified = table.Column<bool>(type: "bit", nullable: false),
                    LastReason = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    ImportedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SpecialApplications", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KeaStudents_Year_District_Rank",
                table: "KeaStudents",
                columns: new[] { "Year", "District", "Rank" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Allotments_SpecialApplicationId",
                table: "Allotments",
                column: "SpecialApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_SpecialApplications_Year_ApplicationNo",
                table: "SpecialApplications",
                columns: new[] { "Year", "ApplicationNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SpecialApplications_Year_District",
                table: "SpecialApplications",
                columns: new[] { "Year", "District" });

            migrationBuilder.AddForeignKey(
                name: "FK_Allotments_SpecialApplications_SpecialApplicationId",
                table: "Allotments",
                column: "SpecialApplicationId",
                principalTable: "SpecialApplications",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Allotments_SpecialApplications_SpecialApplicationId",
                table: "Allotments");

            migrationBuilder.DropTable(
                name: "SpecialApplications");

            migrationBuilder.DropIndex(
                name: "IX_KeaStudents_Year_District_Rank",
                table: "KeaStudents");

            migrationBuilder.DropIndex(
                name: "IX_Allotments_SpecialApplicationId",
                table: "Allotments");

            migrationBuilder.DropColumn(
                name: "ExtraReason",
                table: "Seats");

            migrationBuilder.DropColumn(
                name: "IsExtra",
                table: "Seats");

            migrationBuilder.DropColumn(
                name: "OriginalCategory",
                table: "Seats");

            migrationBuilder.DropColumn(
                name: "OriginalGender",
                table: "Seats");

            migrationBuilder.DropColumn(
                name: "OriginalScInternal",
                table: "Seats");

            migrationBuilder.DropColumn(
                name: "SpecialApplicationId",
                table: "Allotments");

            migrationBuilder.AlterColumn<string>(
                name: "SpecialClaim",
                table: "KeaStudents",
                type: "nvarchar(3)",
                maxLength: 3,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(40)",
                oldMaxLength: 40,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_KeaStudents_Year_Rank",
                table: "KeaStudents",
                columns: new[] { "Year", "Rank" },
                unique: true);
        }
    }
}
