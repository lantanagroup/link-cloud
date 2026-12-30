using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Downloads;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

public interface IWorksheetDownloadService
{
    Task<WorksheetDownloadResult> GetAsync(string worksheetId, string? locale, CancellationToken cancellationToken = default);
}
