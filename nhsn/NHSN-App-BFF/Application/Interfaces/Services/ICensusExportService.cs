using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

// Epic. The census downloads, built from the snapshot the census pull keeps, so a download reads nothing
// more from the EHR. Chooses the census columns and file names; IExportFileService builds the files.
public interface ICensusExportService
{
    // One list as a CSV of FHIR patient ID, last name and first name. Null when the list key is unknown.
    // Throws PatientListRetrievalFailedException when there is no snapshot and the EHR cannot be read.
    Task<ExportFile?> ExportListAsync(string listKey, CancellationToken cancellationToken = default);

    // All six lists as a zip holding one such CSV per list, in slot order.
    Task<ExportFile> ExportAllAsync(CancellationToken cancellationToken = default);
}
