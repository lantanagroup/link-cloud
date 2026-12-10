using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LantanaGroup.Link.Report.Migrations
{
    /// <inheritdoc />
    public partial class AddReportLifecycleStatus : Migration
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
                name: "ErrorMessage",
                table: "ReportEntry",
                type: "nvarchar(max)",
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
                name: "ReportScheduleStatusRefreshRequest",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReportScheduleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportScheduleStatusRefreshRequest", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntries_Schedule_PatientReportingStatus",
                table: "ReportEntry",
                columns: new[] { "ReportScheduleId", "PatientReportingStatus" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReportScheduleStatusRefreshRequest");

            migrationBuilder.DropIndex(
                name: "IX_ReportEntries_Schedule_PatientReportingStatus",
                table: "ReportEntry");

            migrationBuilder.DropColumn(
                name: "ReportStatus",
                table: "ReportSchedule");

            migrationBuilder.DropColumn(
                name: "ErrorMessage",
                table: "ReportEntry");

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
