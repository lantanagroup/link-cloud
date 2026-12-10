using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LantanaGroup.Link.Report.Migrations
{
    /// <inheritdoc />
    public partial class EnsureUniqueReportEntryPerSchedulePatient : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ReportEntries_Schedule_Patient",
                table: "ReportEntry");

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntries_Schedule_Patient",
                table: "ReportEntry",
                columns: new[] { "ReportScheduleId", "PatientId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ReportEntries_Schedule_Patient",
                table: "ReportEntry");

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntries_Schedule_Patient",
                table: "ReportEntry",
                columns: new[] { "ReportScheduleId", "PatientId" });
        }
    }
}
