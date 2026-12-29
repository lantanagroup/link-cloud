namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Downloads;

public enum WorksheetDownloadStatus
{
    Ok,
    UnknownWorksheet,
    VendorNotSelected,
    InvalidLocale,
    AssetsUnavailable,
    MalformedText
}
