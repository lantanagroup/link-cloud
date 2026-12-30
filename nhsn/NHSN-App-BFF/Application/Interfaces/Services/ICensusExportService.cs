using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

// Epic. The census downloads, built from the snapshot the census pull keeps, so a download reads nothing
// more from the EHR. Chooses the census columns and file names; IExportFileService builds the files.
public interface ICensusExportService
{
    // One list as a CSV of FHIR patient ID, last name and first name. Null when the list key is unknown.
    // Throws PatientListRetrievalFailedException when there is no snapshot and the EHR cannot be read.
    // The column headers are in the locale when the BFF has its text, otherwise in English.
    Task<ExportFile?> ExportListAsync(string listKey, string? locale, CancellationToken cancellationToken = default);

    // All six lists as a zip holding one such CSV per list, in slot order.
    Task<ExportFile> ExportAllAsync(string? locale, CancellationToken cancellationToken = default);

    Task<ExportFile?> ExportSftpFileAsync(string fileName, string? locale, CancellationToken cancellationToken = default);

    Task<ExportFile?> ExportAllSftpFilesAsync(string? locale, CancellationToken cancellationToken = default);
}
