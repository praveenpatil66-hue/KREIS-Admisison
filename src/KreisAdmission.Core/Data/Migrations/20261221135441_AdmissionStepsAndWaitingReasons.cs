using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KreisAdmission.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AdmissionStepsAndWaitingReasons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DraftStep",
                table: "Allotments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReportedOn",
                table: "Allotments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WaitingNote",
                table: "Allotments",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WaitingReason",
                table: "Allotments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "WaitingReasonAt",
                table: "Allotments",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DraftStep",
                table: "Allotments");

            migrationBuilder.DropColumn(
                name: "ReportedOn",
                table: "Allotments");

            migrationBuilder.DropColumn(
                name: "WaitingNote",
                table: "Allotments");

            migrationBuilder.DropColumn(
                name: "WaitingReason",
                table: "Allotments");

            migrationBuilder.DropColumn(
                name: "WaitingReasonAt",
                table: "Allotments");
        }
    }
}
