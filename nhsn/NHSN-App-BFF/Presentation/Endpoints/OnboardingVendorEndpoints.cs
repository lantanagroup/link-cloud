using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;

namespace LantanaGroup.Link.Nhsn.App.Bff.Presentation.Endpoints;

// The EHR vendor, chosen on the Dashboard and changed from the header of every onboarding screen.
// It belongs to the facility rather than to a task, so it has its own route and no If-Match.
public class OnboardingVendorEndpoints : IApi
{
    public void RegisterEndpoints(WebApplication app)
    {
        var group = app.MapGroup("/api/nhsn-app-bff/onboarding/vendor")
            .WithTags("OnboardingVendor")
            .RequireAuthorization("AuthenticatedUser");

        group.MapPut("/", async (SelectVendorRequest request, IFacilitySettingsService service, CancellationToken cancellationToken) =>
                Results.Accepted(value: await service.SelectVendorAsync(request.Vendor, cancellationToken)))
            .WithName("SelectOnboardingVendor")
            .Produces<OnboardingTasksResponse>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .WithSummary("Set the facility's EHR vendor.")
            .WithDescription("Choosing a vendor makes Facility Details available. Returns every task's status. Once " +
                "Facility Details is complete the vendor is written to Tenant straight away (502 if it " +
                "can't be reached, and nothing changes); before that, Facility Details writes it when it " +
                "completes. Switching to a different vendor resets the Complete tasks that depend on it " +
                "(Patients of Interest, MRN Rules when its samples come from the census, Test and Status) " +
                "for re-check. No task's RowVersion changes. 400 when the body can't be read; 422 with " +
                "vendor: invalidOption for a value that isn't a vendor. 403 without FACADMIN; 409 while " +
                "another save for this facility is in flight.");
    }
}
