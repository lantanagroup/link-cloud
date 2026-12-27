using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Downloads;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace LantanaGroup.Link.Nhsn.App.Bff.Presentation.Endpoints;

public class WorksheetEndpoints : IApi
{
    public void RegisterEndpoints(WebApplication app)
    {
        var group = app.MapGroup("/api/nhsn-app-bff/worksheets")
            .WithTags("Worksheets")
            .RequireAuthorization("AuthenticatedUser");

        group.MapGet("/{worksheetId}", async (
                string worksheetId,
                [FromQuery(Name = NhsnAppConstants.LocaleQueryParameter)] string? locale,
                IWorksheetDownloadService worksheetService,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                var result = await worksheetService.GetAsync(
                    HtmlInputSanitizer.SanitizeAndRemove(worksheetId),
                    locale is null ? null : HtmlInputSanitizer.SanitizeAndRemove(locale),
                    cancellationToken);

                httpContext.Response.Headers.CacheControl = CacheControlHeaderValue.NoStoreString;
                if (result.Status == WorksheetDownloadStatus.Ok)
                {
                    httpContext.Response.Headers[HeaderNames.ContentLanguage] = result.Locale;
                }

                return result.Status switch
                {
                    WorksheetDownloadStatus.Ok => Results.File(result.Content!, DownloadConstants.XlsxContentType, result.FileName),
                    WorksheetDownloadStatus.UnknownWorksheet => Results.NotFound(),
                    WorksheetDownloadStatus.VendorNotSelected => Results.Problem(
                        title: DownloadConstants.VendorNotSelectedTitle,
                        statusCode: StatusCodes.Status400BadRequest),
                    WorksheetDownloadStatus.InvalidLocale => Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        [NhsnAppConstants.LocaleQueryParameter] = ["The requested locale is not valid."]
                    }),
                    WorksheetDownloadStatus.AssetsUnavailable => Results.Problem(
                        title: DownloadConstants.DownloadUnavailableTitle,
                        statusCode: StatusCodes.Status503ServiceUnavailable),
                    WorksheetDownloadStatus.MalformedText => Results.Problem(
                        title: DownloadConstants.InvalidWorksheetTextTitle,
                        statusCode: StatusCodes.Status500InternalServerError),
                    _ => Results.Problem(statusCode: StatusCodes.Status500InternalServerError)
                };
            })
            .WithName("GetWorksheet")
            .Produces(StatusCodes.Status200OK, contentType: DownloadConstants.XlsxContentType)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithSummary("Download one onboarding worksheet (.xlsx) in the requested language.")
            .WithDescription("worksheetId: full, server-connection, hsloc-mappings, encounter-mappings, " +
                "patients-of-interest or facility-identity. Every download is the vendor's full worksheet " +
                "(Epic or Cerner), or only the step's tabs of it. full, patients-of-interest and " +
                "facility-identity need a vendor; the other steps use the Epic one until one is chosen. " +
                "locale is optional (default en-US); when there is no text file for it the download is in en-US. " +
                "Content-Language names the locale used. Tab names, dropdown values and formulas are never " +
                "translated. 400 when the file needs a vendor and none is chosen, or the locale is not valid; " +
                "404 for an unknown id; 503 when the file or its English text is missing; 500 when its text " +
                "file names a cell the template cannot take.");

        group.MapPut("/hsloc-codes", async (
                IWorksheetHslocCodesService hslocCodesService,
                CancellationToken cancellationToken) =>
            {
                var result = await hslocCodesService.UpdateAsync(cancellationToken);
                return result.Status switch
                {
                    HslocCodesUpdateStatus.Ok => Results.Accepted(value: new HslocCodesUpdateResponse(result.CodeCount, result.Worksheets!)),
                    HslocCodesUpdateStatus.NoCodes => Results.Problem(
                        title: DownloadConstants.HslocCodesEmptyTitle,
                        statusCode: StatusCodes.Status502BadGateway),
                    HslocCodesUpdateStatus.WorksheetsUnavailable => Results.Problem(
                        title: DownloadConstants.HslocCodesUnavailableTitle,
                        statusCode: StatusCodes.Status503ServiceUnavailable),
                    _ => Results.Problem(statusCode: StatusCodes.Status500InternalServerError)
                };
            })
            .WithName("UpdateWorksheetHslocCodes")
            .Produces<HslocCodesUpdateResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithSummary("Replace the HSLOC codes saved in the worksheet templates with Normalization's active list.")
            .WithDescription("No body. Reads Normalization's active HSLOC codes once and writes them into the " +
                "_hslocCodes tab of the Epic and Cerner full worksheets, which the HSLOC tab's dropdown reads. " +
                "Downloads never call Normalization, so run this after a new HSLOC version is loaded there. " +
                "202 with the code count and the worksheets rewritten; 502 when Normalization fails or returns " +
                "no active codes (the worksheets are left unchanged); 503 when a worksheet is missing.");
    }

    public sealed record HslocCodesUpdateResponse(int CodeCount, IReadOnlyList<string> Worksheets);
}
