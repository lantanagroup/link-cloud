using LantanaGroup.Link.Shared.Application.Models;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reporting;

// One measure in a reporting period. Frequency is the cadence DMRP's measure mapping carries; the
// UI turns it into the table's Measure Type label. Null when DMRP could not resolve the mapping.
public record ReportingPlanMeasure
{
    public required string Name { get; init; }

    public Frequency? Frequency { get; init; }
}

// One reporting period in the facility-facing reporting plan table -- mirrors DMRP's
// FacilityReportingPlanPeriodModel, narrowed to what the table renders.
public record ReportingPlanRow
{
     public required string Month { get; init; }

    public required int MonthNumber { get; init; }

    public required int Year { get; init; }

    public required IReadOnlyList<ReportingPlanMeasure> Measures { get; init; }
}

public record ReportingPlan
{
    public required IReadOnlyList<ReportingPlanRow> Rows { get; init; }
}
