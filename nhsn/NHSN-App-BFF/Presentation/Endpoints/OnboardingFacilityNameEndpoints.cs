using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;

namespace LantanaGroup.Link.Nhsn.App.Bff.Presentation.Endpoints;

// The facility's display name, renamed from the header of the Dashboard and the onboarding screens.
// Like the vendor it belongs to the facility rather than to a task, so it has its own route and no
// If-Match. /userinfo returns the renamed name.
public class OnboardingFacilityNameEndpoints : IApi
{
    public void RegisterEndpoints(WebApplication app)
    {
        var group = app.MapGroup("/api/nhsn-app-bff/onboarding/facility-name")
            .WithTags("OnboardingFacilityName")
            .RequireAuthorization("AuthenticatedUser");

        group.MapPut("/", async (RenameFacilityRequest request, IFacilitySettingsService service, CancellationToken cancellationToken) =>
            {
                await service.RenameFacilityAsync(request.FacilityName, cancellationToken);
                return Results.NoContent();
            })
            .WithName("RenameOnboardingFacility")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .WithSummary("Rename the facility.")
            .WithDescription("Stores the facility's display name, which /userinfo then returns in place of the name " +
                "in the token. Trimmed; 1-100 characters with no angle brackets, control or format " +
                "characters (422 with field errors otherwise, including for null). Once Facility " +
                "Details is complete the name is written to Tenant straight away (502 if it can't be " +
                "reached, and nothing changes); before that, Facility Details writes it when it completes. " +
                "Changes no task and resets nothing. 403 without FACADMIN; 409 while another save for " +
                "this facility is in flight.");
    }
}
