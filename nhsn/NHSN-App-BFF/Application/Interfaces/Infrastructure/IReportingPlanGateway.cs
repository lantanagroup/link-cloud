using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reporting;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;

/// <summary>
/// Resolves which NHSN measures a facility can generate a report for: enrolled on its DMRP
/// reporting plan, mapped to a dQM, and that dQM has a measure-definition loaded in MeasureEval.
/// </summary>
public interface IReportingPlanGateway
{
    /// <summary>
    /// The facility's reporting plan for the current period and the five after it, as DMRP holds
    /// it. Periods with no plan on record are projected from the current enrollment and flagged.
    /// A facility with no plan at all, or one Tenant does not know yet, answers no rows -- not an
    /// error. This is a read: it never asks DMRP to refresh.
    /// </summary>
    Task<ReportingPlan> GetReportingPlanAsync(string facilityId, CancellationToken cancellationToken = default);

    /// <summary>
    /// A facility whose reporting plan measures are all unsupported in MeasureEval (or has no
    /// plan at all) answers an empty list -- not an error. Zero available measures is the honest
    /// state a facility can be in, not a failure to resolve one.
    /// </summary>
    Task<IReadOnlyList<AvailableMeasure>> GetAvailableMeasuresAsync(string facilityId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ensures the facility has a DMRP reporting plan for ACH Monthly for the current reporting
    /// period, creating the measure mapping first if DMRP has none yet. Returns <c>false</c> (not
    /// an error) when the facility is already enrolled for this period.
    /// </summary>
    /// <remarks>
    /// The facility must already exist in Tenant: DMRP rejects a plan for a facility it cannot
    /// find, and that rejection surfaces here as a failure.
    /// </remarks>
    Task<bool> EnsureFacilityEnrolledInMeasureAsync(string facilityId, CancellationToken cancellationToken = default);
}
