using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

namespace LantanaGroup.Link.Nhsn.App.Bff.Presentation.Endpoints;

// The blank worksheets a facility downloads, completes offline and sends back to its IT staff.
public class WorksheetEndpoints : IApi
{
    private const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public void RegisterEndpoints(WebApplication app)
    {
        var group = app.MapGroup("/api/nhsn-app-bff/worksheets")
            .WithTags("Worksheets")
            .RequireAuthorization("AuthenticatedUser");

        group.MapGet("/hsloc-mappings", (IWebHostEnvironment environment) =>
            {
                const string fileName = "HSLOC_mappings.xlsx";
                var filePath = Path.Combine(environment.ContentRootPath, "StaticAssets", "worksheets", fileName);

                return File.Exists(filePath)
                    ? Results.File(filePath, XlsxContentType, fileName)
                    : Results.NotFound();
            })
            .WithName("GetHslocMappingsWorksheet")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("The HSLOC mapping worksheet (.xlsx).")
            .WithDescription("Local location codes to fill in, to be mapped to HSLOC codes.");

        group.MapGet("/encounter-mappings", (IWebHostEnvironment environment) =>
            {
                const string fileName = "encounter_mappings.xlsx";
                var filePath = Path.Combine(environment.ContentRootPath, "StaticAssets", "worksheets", fileName);

                return File.Exists(filePath)
                    ? Results.File(filePath, XlsxContentType, fileName)
                    : Results.NotFound();
            })
            .WithName("GetEncounterMappingsWorksheet")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("The Encounter mapping worksheet (.xlsx).")
            .WithDescription("Local Encounter.type codes to fill in, to be mapped to CPT or SNOMED codes.");
    }
}

