namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Downloads;

public sealed record WorksheetDownloadResult(
    WorksheetDownloadStatus Status,
    byte[]? Content = null,
    string? FileName = null,
    string? Locale = null);
