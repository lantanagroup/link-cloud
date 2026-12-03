using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LantanaGroup.Link.Report.Migrations
{
    /// <inheritdoc />
    public partial class AddReportScheduleStatusRefreshQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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
        }
    }
}
