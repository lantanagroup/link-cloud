using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LantanaGroup.Link.Report.Migrations
{
    /// <inheritdoc />
    public partial class MovePatientStatusErrorToReportEntry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ErrorMessage",
                table: "ReportEntry",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE [entry]
                SET [ErrorMessage] = [failure].[ErrorMessage]
                FROM [ReportEntry] AS [entry]
                CROSS APPLY (
                    SELECT TOP (1) [history].[ErrorMessage]
                    FROM [ReportEntryPatientStatusHistory] AS [history]
                    WHERE [history].[ReportEntryId] = [entry].[Id]
                      AND [history].[OccurredAt] = [entry].[PatientReportingStatusUpdatedOn]
                      AND [history].[IsSuccess] = 0
                      AND [history].[ErrorMessage] IS NOT NULL
                    ORDER BY [history].[Id]
                ) AS [failure]
                WHERE [entry].[PatientReportingStatus] = N'Failed';
                """);

            migrationBuilder.DropTable(
                name: "ReportEntryPatientStatusHistory");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ErrorMessage",
                table: "ReportEntry");

            migrationBuilder.CreateTable(
                name: "ReportEntryPatientStatusHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsSuccess = table.Column<bool>(type: "bit", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ProcessingTime = table.Column<long>(type: "bigint", nullable: true),
                    ReportEntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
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
    }
}
