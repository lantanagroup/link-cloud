using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Nhsn.App.Bff.Presentation.Endpoints;

// The census step: Cerner's sFTP connection test and file preview, and Epic's patient lists, all
// served live by Data Acquisition.
public class PatientsOfInterestEndpoints : IApi
{
    private const int MaxPageSize = 100;

    public void RegisterEndpoints(WebApplication app)
    {
        var group = app.MapGroup("/api/nhsn-app-bff/patients-of-interest")
            .WithTags("PatientsOfInterest")
            .RequireAuthorization("AuthenticatedUser");

        group.MapPost("/sftp-connection-tests", async (
                SftpConfig config,
                IPatientsOfInterestService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.TestSftpConnectionAsync(config, cancellationToken);
                return Results.Ok(result);
            })
            .WithName("TestSftpConnection")
            .Produces<ConnectionResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("Test a Cerner sFTP connection and cache the files it returns.")
            .WithDescription("Cerner only. Saves the given connection details, then tests them. When a " +
                "username and password are supplied, the files in the report directory and " +
                "their patients are cached for GetSftpFiles, not returned here; a test that " +
                "leaves them blank checks the saved credentials and lists no files.");

        group.MapGet("/sftp-files", async (IPatientsOfInterestService service, CancellationToken cancellationToken) =>
            {
                var files = await service.GetSftpFilesAsync(cancellationToken);
                return Results.Ok(files);
            })
            .WithName("GetSftpFiles")
            .Produces<IReadOnlyList<SftpFile>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("List the files from the last sFTP connection test.")
            .WithDescription("Cerner only. Served from cache, not a fresh call — empty until a connection " +
                "test has run for this facility.");

        group.MapPost("/list-queries", async (
                PatientListQueryRequest request,
                IPatientsOfInterestService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.QueryPatientListAsync(request.ListKey, cancellationToken);
                return Results.Ok(result);
            })
            .WithName("QueryPatientList")
            .Produces<CensusListResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status424FailedDependency)
            .WithSummary("Run one of Epic's six patient-list census queries.")
            .WithDescription("Epic only. Every patient on this one list, for downloads, from the snapshot " +
                "the census pull keeps (the six lists are read once when there is none). An " +
                "unknown list returns no patients; 424 when the EHR cannot read the lists.");

        group.MapGet("/lists/{listKey}/patients", async (
                string listKey,
                IPatientsOfInterestService service,
                CancellationToken cancellationToken,
                int page = 1,
                int pageSize = 10,
                string? search = null,
                CensusPatientSort sortBy = CensusPatientSort.Id,
                bool descending = false) =>
            {
                if (!Enum.IsDefined(sortBy))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["sortBy"] = ["Sort by Id, LastName or FirstName."]
                    });
                }

                var result = await service.GetPatientListPageAsync(
                    listKey.Sanitize(),
                    new CensusPatientQuery
                    {
                        Page = Math.Max(page, 1),
                        PageSize = Math.Clamp(pageSize, 1, MaxPageSize),
                        Search = string.IsNullOrWhiteSpace(search) ? null : search.Sanitize().Trim(),
                        SortBy = sortBy,
                        Descending = descending
                    },
                    cancellationToken);
                return result is null ? Results.NotFound() : Results.Ok(result);
            })
            .WithName("GetPatientListPage")
            .Produces<Paged<CensusPatient>>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status424FailedDependency)
            .WithSummary("One page of one Epic patient list's patients.")
            .WithDescription("Epic only. Served from the snapshot the census pull keeps for 30 minutes, so " +
                "paging, search and sorting cause no EHR read; with no snapshot, the six lists are " +
                "read once and kept. Returns the requested page (default 10, at most 100). search " +
                "matches the patient id or name; sortBy is Id, LastName or FirstName. 404 for an " +
                "unknown list key; 424 when the EHR cannot read the lists.");

        group.MapGet("/list-queries", async (
                IPatientsOfInterestService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.QueryPatientListsAsync(cancellationToken);
                return Results.Ok(result);
            })
            .WithName("QueryPatientLists")
            .Produces<IReadOnlyList<CensusListResult>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status424FailedDependency)
            .WithSummary("Run all six of Epic's patient-list census queries in one call.")
            .WithDescription("Epic only. Served from the snapshot the census pull keeps (the six lists are read once " +
                "when there is none). Data Acquisition resolves every configured list from the EHR in a " +
                "single round trip, so a FhirId it can't read fails the whole call (424) rather " +
                "than just its own list; the problem's listKey extension names which of the six " +
                "fields that id belongs to, when it can be determined.");

        group.MapGet("/lists/{listKey}/export", async (
                string listKey,
                ICensusExportService exports,
                CancellationToken cancellationToken,
                string? locale = null) =>
            {
                var export = await exports.ExportListAsync(listKey.Sanitize(), locale?.Sanitize(), cancellationToken);
                return export is null
                    ? Results.NotFound()
                    : Results.File(export.Content, export.ContentType, export.FileName);
            })
            .WithName("ExportPatientList")
            .Produces<Stream>(StatusCodes.Status200OK, NhsnAppConstants.ContentTypes.Csv)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status424FailedDependency)
            .WithSummary("Download one Epic patient list as a CSV.")
            .WithDescription("Epic only. A CSV named census-{listKey}.csv with a row per patient on the list " +
                "(FHIR patient ID, last name, first name), built from the snapshot the census pull " +
                "keeps, so it causes no EHR read when a snapshot exists. The optional locale query " +
                "parameter (for example es) sets the language of the header row; English when it is " +
                "left out or the BFF has no text for it. 404 for an unknown list key; " +
                "424 when there is no snapshot and the EHR cannot read the lists.");

        group.MapGet("/lists/export", async (
                ICensusExportService exports,
                CancellationToken cancellationToken,
                string? locale = null) =>
            {
                var export = await exports.ExportAllAsync(locale?.Sanitize(), cancellationToken);
                return Results.File(export.Content, export.ContentType, export.FileName);
            })
            .WithName("ExportPatientLists")
            .Produces<Stream>(StatusCodes.Status200OK, NhsnAppConstants.ContentTypes.Zip)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status424FailedDependency)
            .WithSummary("Download all six Epic patient lists as a zip of CSVs.")
            .WithDescription("Epic only. A zip named census-results-all-lists.zip holding one census-{listKey}.csv " +
                "per list, in slot order, built from the snapshot the census pull keeps. The optional " +
                "locale query parameter sets the language of each header row, as for one list. 424 when " +
                "there is no snapshot and the EHR cannot read the lists.");

        group.MapGet("/sftp-files/{fileName}/export", async (
                string fileName,
                ICensusExportService exports,
                CancellationToken cancellationToken,
                string? locale = null) =>
            {
                var export = await exports.ExportSftpFileAsync(fileName.Sanitize(), locale?.Sanitize(), cancellationToken);
                return export is null
                    ? Results.NotFound()
                    : Results.File(export.Content, export.ContentType, export.FileName);
            })
            .WithName("ExportSftpFile")
            .Produces<Stream>(StatusCodes.Status200OK, NhsnAppConstants.ContentTypes.Csv)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Download one Cerner census file from the last validation as a CSV.")
            .WithDescription("Cerner only. A CSV named census-{file}.csv with a row per patient (FHIR patient ID, " +
                "last name, first name, admit date), built from the files the last validation kept, so " +
                "it reads nothing from the SFTP server. The optional locale query parameter sets the " +
                "language of the header row; English when it is left out or the BFF has no text for it. " +
                "404 when the validation kept no such file, including when it has expired.");

        group.MapGet("/sftp-files/export", async (
                ICensusExportService exports,
                CancellationToken cancellationToken,
                string? locale = null) =>
            {
                var export = await exports.ExportAllSftpFilesAsync(locale?.Sanitize(), cancellationToken);
                return export is null
                    ? Results.NotFound()
                    : Results.File(export.Content, export.ContentType, export.FileName);
            })
            .WithName("ExportSftpFiles")
            .Produces<Stream>(StatusCodes.Status200OK, NhsnAppConstants.ContentTypes.Zip)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Download every Cerner census file from the last validation as a zip of CSVs.")
            .WithDescription("Cerner only. A zip named census-results-all-files.zip holding one CSV per file, as for " +
                "one file. 404 when the validation kept no files, including when it has expired.");

        group.MapPut("/sftp-credentials", async (
                SftpCredentialsRequest request,
                IPatientsOfInterestService service,
                CancellationToken cancellationToken) =>
            {
                await service.SaveSftpCredentialsAsync(request, cancellationToken);
                return Results.Accepted();
            })
            .WithName("SaveSftpCredentials")
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("Store Cerner sFTP credentials.")
            .WithDescription("Write-only — never echoed back by any read. Forwarded toward Data " +
                "Acquisition's credentials store; the BFF does not retain the values itself.");

        group.MapPut("/acknowledgement", async (
                AcknowledgementRequest request,
                IPatientsOfInterestService service,
                CancellationToken cancellationToken) =>
            {
                await service.AcknowledgeCensusAsync(request, cancellationToken);
                return Results.Accepted();
            })
            .WithName("AcknowledgeCensus")
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("Record the facility's census-accuracy acknowledgement.")
            .WithDescription("Append-only — every call adds a new attestation row rather than updating one.");
    }
}
