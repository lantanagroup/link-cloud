using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LantanaGroup.Link.Report.Migrations
{
    /// <inheritdoc />
    public partial class AddNhsnOrgIdToReportSchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NhsnOrgId",
                table: "ReportSchedule",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // No facility has an NHSN org id when this column arrives, so the value every existing report
            // would resolve to is its facility id, which its folder is already named after. Storing it
            // fixes those reports too, so setting an org id mid-report can't mix identifiers in them.
            //
            // EXEC keeps the statement from being compiled with the rest of its batch: the generated
            // idempotent script adds the column in the same batch, and SQL Server rejects a batch that
            // names a column which does not exist yet.
            migrationBuilder.Sql("EXEC(N'UPDATE [ReportSchedule] SET [NhsnOrgId] = [FacilityId] WHERE [NhsnOrgId] IS NULL;')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NhsnOrgId",
                table: "ReportSchedule");
        }
    }
}
