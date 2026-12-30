namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Downloads;

public enum HslocCodesUpdateStatus
{
    Ok,
    NoCodes,
    WorksheetsUnavailable
}

public sealed record HslocCodesUpdateResult(
    HslocCodesUpdateStatus Status,
    int CodeCount = 0,
    IReadOnlyList<string>? Worksheets = null);
