using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Downloads;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

public interface IWorksheetHslocCodesService
{
    Task<HslocCodesUpdateResult> UpdateAsync(CancellationToken cancellationToken = default);
}
