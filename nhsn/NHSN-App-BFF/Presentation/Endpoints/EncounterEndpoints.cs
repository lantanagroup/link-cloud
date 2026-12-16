using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reference;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Shared.Application.Models.Requests;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Nhsn.App.Bff.Presentation.Endpoints;

public class EncounterEndpoints : IApi
{
    public void RegisterEndpoints(WebApplication app)
    {
        var group = app.MapGroup("/api/nhsn-app-bff/encounter")
            .WithTags("Encounter")
            .RequireAuthorization("AuthenticatedUser");

        group.MapGet("/encounter-codes", async (IReferenceDataService referenceData, CancellationToken cancellationToken) =>
                Results.Ok(await referenceData.GetEncounterCodesAsync(cancellationToken)))
            .WithName("GetEncounterCodes")
            .Produces<IReadOnlyList<EncounterCode>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("CPT/SNOMED reference codes for the Encounter Mapping step, read live from Terminology.")
            .WithDescription("Returns every code loaded under each configured CodeSystem; the UI filters it " +
                "client-side.");

        group.MapGet("/encounter-codes/page", async (
                    IReferenceDataService referenceData,
                    CancellationToken cancellationToken,
                    string? search = null,
                    string? system = null,
                    int pageNumber = 1,
                    int? pageSize = null) =>
                {
                    var text = string.IsNullOrWhiteSpace(search) ? null : search.Sanitize().Trim();
                    if (text is { Length: < FieldValidationRules.EncounterCodeSearchMinLength })
                    {
                        return Results.ValidationProblem(new Dictionary<string, string[]>
                        {
                            ["search"] = [$"Search needs at least {FieldValidationRules.EncounterCodeSearchMinLength} characters."]
                        });
                    }

                    return Results.Ok(await referenceData.GetEncounterCodePageAsync(
                        text,
                        string.IsNullOrWhiteSpace(system) ? null : system.Sanitize(),
                        Math.Max(pageNumber, 1),
                        pageSize is { } size ? Math.Clamp(size, 1, PagingRequest.MaximumPageSize) : null,
                        cancellationToken));
                })
            .WithName("GetEncounterCodePage")
            .Produces<PagedConfigModel<EncounterCode>>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("A page of CPT/SNOMED reference codes, read live from Terminology.")
            .WithDescription("Optional `system` (a configured code system label such as CPT, or its url) limits the page to one system; " +
                "without it every configured system forms one list. `search` needs at least 3 " +
                "characters (Terminology's rule). pageSize is clamped to 1-100 and defaults to 10. " +
                "Returns { records, metadata }.");

        group.MapGet("/encounter-codes/lookup",async (string system, string code, IReferenceDataService referenceData, CancellationToken cancellationToken) =>
                Results.Ok(await referenceData.LookupEncounterCodeAsync(system.Sanitize(), code.Sanitize(), cancellationToken)))
            .WithName("LookupEncounterCode")
            .Produces<EncounterCodeDetail?>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("The source CodeSystem's name/version for one encounter code.")
            .WithDescription("CodeSystem/$lookup, for the reference tab's detail panel. Returns a null body " +
                "when Terminology has no CodeSystem loaded for `system`, or `code` is not one " +
                "of its members — not an error condition.");
    }
}
