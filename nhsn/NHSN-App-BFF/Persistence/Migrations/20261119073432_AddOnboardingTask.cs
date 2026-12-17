using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LantanaGroup.Link.Nhsn.App.Bff.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOnboardingTask : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OnboardingTask",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FacilityId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TaskKey = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    RecheckReason = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    SchemaVersion = table.Column<int>(type: "int", nullable: false),
                    DraftJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    WorkflowJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DataHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    UpdatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OnboardingTask", x => x.Id);
                    table.CheckConstraint("CK_OnboardingTask_RecheckReason", "[RecheckReason] IS NULL OR [RecheckReason] IN (N'Facility', N'Server', N'Hsloc', N'Encounter', N'Poi', N'Identity', N'Mrn', N'Test', N'Status')");
                    table.CheckConstraint("CK_OnboardingTask_Status", "[Status] IN (N'InProgress', N'Complete')");
                    table.CheckConstraint("CK_OnboardingTask_TaskKey", "[TaskKey] IN (N'Facility', N'Server', N'Hsloc', N'Encounter', N'Poi', N'Identity', N'Mrn', N'Test', N'Status')");
                });

            migrationBuilder.CreateIndex(
                name: "UQ_OnboardingTask_FacilityId_TaskKey",
                table: "OnboardingTask",
                columns: new[] { "FacilityId", "TaskKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OnboardingTask");
        }
    }
}
