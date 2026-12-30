using LantanaGroup.Link.Shared.Application.Models;

namespace LantanaGroup.Link.Shared.Application.Models.Integration.Report;

/// <summary>
/// Schedule aggregates for the dashboard. Status mapping, from the report status
/// (<c>Enums.Reporting.ReportStatus</c>): in flight is Pending; submitted is Completed;
/// not submitted is CompletedNotSubmitted; failed is Failure, a report whose patients have all
/// finished and at least one of them failed. A report with no report status, or one that is
/// Canceled, is in none of the four. Soft-deleted reports are not counted.
/// Days are UTC calendar days.
/// </summary>
public sealed class ReportActivityCountRequest
{
    public int Days { get; set; } = AggregateCountLimits.DefaultDays;

    /// <summary>When set, only these facilities. Mutually exclusive with <see cref="ExcludeFacilityIds"/>.</summary>
    public List<string>? FacilityIds { get; set; }

    /// <summary>When set, every facility except these. Mutually exclusive with <see cref="FacilityIds"/>.</summary>
    public List<string>? ExcludeFacilityIds { get; set; }
}

public sealed class ReportActivityCounts
{
    public long InFlight { get; set; }
    public long Submitted { get; set; }
    public long NotSubmitted { get; set; }
    public long Failed { get; set; }
    public DateTime? OldestInFlightUtc { get; set; }
    public List<ReportDayCount> CreatedPerDay { get; set; } = [];
}

public sealed class ReportDayCount
{
    public string Day { get; set; } = "";
    public long Count { get; set; }
}
