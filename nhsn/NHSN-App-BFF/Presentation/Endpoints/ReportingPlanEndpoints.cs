using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reporting;

namespace LantanaGroup.Link.Nhsn.App.Bff.Presentation.Endpoints;

// The facility's reporting plan as DMRP holds it, which the Reporting Plan step shows, and the
// measures a facility can actually report on, which the Generate Test Report step offers in its
// picker. Each is read fresh rather than from a shared cache: the plan changes once the facility
// is created and enrolled, and a stale copy would show a plan that is no longer the facility's.
public class ReportingPlanEndpoints : IApi
{
    public void RegisterEndpoints(WebApplication app)
    {
        var group = app.MapGroup("/api/nhsn-app-bff/reporting-plan")
            .WithTags("ReportingPlan")
            .RequireAuthorization("AuthenticatedUser");

        group.MapGet("", async (
                IReportingPlanGateway gateway,
                INhsnUserContext userContext,
                CancellationToken cancellationToken) =>
                Results.Ok(await gateway.GetReportingPlanAsync(userContext.RequireFacilityId(), cancellationToken)))
            .WithName("GetReportingPlan")
            .Produces<ReportingPlan>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .WithSummary("The current facility's reporting plan: this period and the five after it.")
            .WithDescription("One row per reporting period, oldest first, naming the NHSN measures the " +
                "facility reports in it. A period DMRP has no plan on record for is projected from the " +
                "facility's current enrollment and flagged. A facility with no plan, or one Link has not " +
                "created yet, gets no rows -- correctly, not as an error.");

        group.MapGet("/measures", async (
                IReportingPlanGateway gateway,
                INhsnUserContext userContext,
                CancellationToken cancellationToken) =>
                Results.Ok(await gateway.GetAvailableMeasuresAsync(userContext.RequireFacilityId(), cancellationToken)))
            .WithName("GetAvailableMeasures")
            .Produces<IReadOnlyList<AvailableMeasure>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("The current facility's reporting-plan measures that MeasureEval can evaluate.")
            .WithDescription("Cross-references the facility's DMRP reporting plan against MeasureEval's " +
                "loaded measure definitions. A facility enrolled only in measures MeasureEval " +
                "has no definition for gets an empty list -- correctly, not as an error.");
    }
}
