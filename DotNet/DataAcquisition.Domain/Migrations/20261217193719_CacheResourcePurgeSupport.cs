using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAcquisition.Domain.Migrations
{
    /// <inheritdoc />
    public partial class CacheResourcePurgeSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DataAcquisitionLogCachedResourceTypes",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DataAcquisitionLogId = table.Column<long>(type: "bigint", nullable: false),
                    ResourceType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataAcquisitionLogCachedResourceTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DataAcquisitionLogCachedResourceTypes_DataAcquisitionLog_DataAcquisitionLogId",
                        column: x => x.DataAcquisitionLogId,
                        principalTable: "DataAcquisitionLog",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DataAcquisitionLogs_CorrelationId_IsDeleted",
                table: "DataAcquisitionLog",
                columns: new[] { "CorrelationId", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "UX_DataAcquisitionLogCachedResourceTypes_Log_ResourceType",
                table: "DataAcquisitionLogCachedResourceTypes",
                columns: new[] { "DataAcquisitionLogId", "ResourceType" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DataAcquisitionLogCachedResourceTypes");

            migrationBuilder.DropIndex(
                name: "IX_DataAcquisitionLogs_CorrelationId_IsDeleted",
                table: "DataAcquisitionLog");
        }
    }
}
