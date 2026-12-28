using System.Runtime.Serialization;
using Link.UI.Services;

namespace Link.UI.Models;

[DataContract]
public sealed class ManifestQueryParameters
{
    [DataMember]
    public string? Q { get; set; }

    [DataMember]
    public string? Sort { get; set; }

    [DataMember]
    public string? Dir { get; set; }

    [DataMember]
    public string? TypeQ { get; set; }

    [DataMember]
    public string? CmpQ { get; set; }

    [DataMember]
    public int Page { get; set; }

    [DataMember]
    public int PageSize { get; set; }

    [DataMember]
    public int TypePage { get; set; }

    [DataMember]
    public int TypeSize { get; set; }

    [DataMember]
    public int CmpPage { get; set; }

    [DataMember]
    public int CmpSize { get; set; }

    [DataMember]
    public int CmpType { get; set; }

    [DataMember]
    public string? Stage { get; set; }

    [DataMember]
    public string? StageMeasure { get; set; }

    [DataMember]
    public int PopPage { get; set; }

    [DataMember]
    public string? Tab { get; set; }
}

[DataContract]
public sealed class PatientGraphQueryParameters
{
    [DataMember]
    public string? FacilityId { get; set; }

    [DataMember]
    public string? ReportId { get; set; }

    [DataMember]
    public string? PatientId { get; set; }

    [DataMember]
    public string? Part { get; set; }

    [DataMember]
    public string? Type { get; set; }

    [DataMember]
    public string? Q { get; set; }

    [DataMember]
    public string? Id { get; set; }

    [DataMember]
    public int Page { get; set; }

    [DataMember]
    public int PageSize { get; set; }
}

[DataContract]
public sealed class TenantListQueryParameters
{
    [DataMember]
    public string? Search { get; set; }

    [DataMember]
    public bool IncludeDeleted { get; set; }

    [DataMember]
    public string? Scope { get; set; }

    [DataMember]
    public string? SortBy { get; set; }

    [DataMember]
    public string? SortOrder { get; set; }

    [DataMember]
    public int Page { get; set; } = 1;

    [DataMember]
    public int PageSize { get; set; }
}

[DataContract]
public sealed class FacilityDetailQueryParameters
{
    [DataMember]
    public string? PlanType { get; set; }

    [DataMember]
    public string? PlanEdit { get; set; }

    [DataMember]
    public int? OrgConfig { get; set; }

    [DataMember]
    public string? OperationId { get; set; }

    [DataMember]
    public string? OperationType { get; set; }

    [DataMember]
    public string? SequenceType { get; set; }

    [DataMember]
    public int? OperationPage { get; set; }
}

[DataContract]
public sealed class RubricsQueryParameters
{
    [DataMember]
    public string? Search { get; set; }

    [DataMember]
    public string? Status { get; set; }

    [DataMember]
    public string? Owner { get; set; }

    [DataMember]
    public string? Sort { get; set; }

    [DataMember]
    public string? Direction { get; set; }

    [DataMember]
    public int Page { get; set; } = 1;

    [DataMember]
    public int PageSize { get; set; } = 20;
}

[DataContract]
public sealed class FacilityTemplatesQueryParameters
{
    [DataMember]
    public int Page { get; set; } = 1;

    [DataMember]
    public int PageSize { get; set; } = FacilityTemplateListRules.DefaultPageSize;

    [DataMember]
    public string? Search { get; set; }

    [DataMember]
    public string? Vendor { get; set; }

    [DataMember]
    public string? Kind { get; set; }

    [DataMember]
    public string SortBy { get; set; } = "name";

    [DataMember]
    public string SortDir { get; set; } = "asc";
}