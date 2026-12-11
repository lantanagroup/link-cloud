namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reporting;

// The facility's reporting plan as the Reporting Plan step shows it: one row per reporting period,
// in chronological order. Empty when DMRP has no plan on record for the facility -- which is every
// facility Tenant has not created yet, so a first pass through onboarding sees no rows.
public record ReportingPlan
{
    public required IReadOnlyList<ReportingPlanRow> Rows { get; init; }
}

public record ReportingPlanRow
{
    public required int Year { get; init; }

    // 1-12, as DMRP read the period in the facility's timezone. A number, not a name: the client
    // owns the wording and the language.
    public required int Month { get; init; }

    // The NHSN measures the facility reports in the period. Never empty: a period with none is
    // left out, so a row always has something to say.
    public required IReadOnlyList<string> Measures { get; init; }

    // True when DMRP has no plan on record for the period and derived it from the facility's
    // current enrollment. The client says so, since a projection is an expectation, not a record.
    public required bool Projected { get; init; }
}
