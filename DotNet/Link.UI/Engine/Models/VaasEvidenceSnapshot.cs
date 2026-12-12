using LantanaGroup.Link.Automation.Link.Validation;
using LantanaGroup.Link.Shared.Application.Models.Integration.Validation;

namespace Automation.UI.Models;

public sealed class VaasEvidenceSnapshot
{
    public string? FacilityId { get; set; }

    public string? ReportId { get; set; }

    public VaasValidator.RubricConfiguration? Configuration { get; set; }

    public string Outcome { get; set; } = "Pending";

    public string? Error { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public Dictionary<string, bool> ExpectedPatientOutcomes { get; set; } = new();

    public List<RubricResultSummaryApiModel>? Results { get; set; }
}