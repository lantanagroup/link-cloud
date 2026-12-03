using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LantanaGroup.Link.Report.Migrations
{
    /// <inheritdoc />
    public partial class AddPatientReportingStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReportStatus",
                table: "ReportSchedule",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PatientReportingStatus",
                table: "ReportEntry",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PatientReportingStatusUpdatedOn",
                table: "ReportEntry",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ValidationMessageCount",
                table: "ReportEntry",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ValidationPassed",
                table: "ReportEntry",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ValidationResultUpdatedOn",
                table: "ReportEntry",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ReportEntryPatientStatusHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReportEntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    IsSuccess = table.Column<bool>(type: "bit", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ProcessingTime = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportEntryPatientStatusHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReportEntryPatientStatusHistory_ReportEntries",
                        column: x => x.ReportEntryId,
                        principalTable: "ReportEntry",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntryPatientStatusHistory_ReportEntryId",
                table: "ReportEntryPatientStatusHistory",
                column: "ReportEntryId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReportEntryPatientStatusHistory");

            migrationBuilder.DropColumn(
                name: "ReportStatus",
                table: "ReportSchedule");

            migrationBuilder.DropColumn(
                name: "PatientReportingStatus",
                table: "ReportEntry");

            migrationBuilder.DropColumn(
                name: "PatientReportingStatusUpdatedOn",
                table: "ReportEntry");

            migrationBuilder.DropColumn(
                name: "ValidationMessageCount",
                table: "ReportEntry");

            migrationBuilder.DropColumn(
                name: "ValidationPassed",
                table: "ReportEntry");

            migrationBuilder.DropColumn(
                name: "ValidationResultUpdatedOn",
                table: "ReportEntry");
        }
    }
}
