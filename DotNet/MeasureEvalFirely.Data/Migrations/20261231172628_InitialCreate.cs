using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LantanaGroup.Link.MeasureEvalFirely.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MeasureDefinitions",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    BundleJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourceHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ImportedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MeasureDefinitions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PatientEvaluationStatuses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FacilityId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PatientId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ReportableEvent = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatientEvaluationStatuses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MeasureLibraries",
                columns: table => new
                {
                    MeasureDefinitionId = table.Column<string>(type: "nvarchar(200)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Version = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Cql = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ElmJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TranslatorVersion = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    TranslatorOptions = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MeasureLibraries", x => new { x.MeasureDefinitionId, x.Name });
                    table.ForeignKey(
                        name: "FK_MeasureLibraries_MeasureDefinitions_MeasureDefinitionId",
                        column: x => x.MeasureDefinitionId,
                        principalTable: "MeasureDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PatientEvaluationReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StatusId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    ReportType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    StartDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Frequency = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ReportTrackingId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Reportable = table.Column<bool>(type: "bit", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatientEvaluationReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PatientEvaluationReports_PatientEvaluationStatuses_StatusId",
                        column: x => x.StatusId,
                        principalTable: "PatientEvaluationStatuses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PatientEvaluationReports_StatusId",
                table: "PatientEvaluationReports",
                column: "StatusId");

            migrationBuilder.CreateIndex(
                name: "IX_PatientEvaluationStatuses_FacilityId_CorrelationId",
                table: "PatientEvaluationStatuses",
                columns: new[] { "FacilityId", "CorrelationId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MeasureLibraries");

            migrationBuilder.DropTable(
                name: "PatientEvaluationReports");

            migrationBuilder.DropTable(
                name: "MeasureDefinitions");

            migrationBuilder.DropTable(
                name: "PatientEvaluationStatuses");
        }
    }
}
