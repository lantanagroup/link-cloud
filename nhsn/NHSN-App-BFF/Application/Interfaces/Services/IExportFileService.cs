using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

// Builds downloadable files from rows of text, for any page that offers a download. It knows nothing about
// what the rows mean: the caller chooses the file name, the columns and the rows. The files are built in
// memory and never stored, because they can hold patient data.
public interface IExportFileService
{
    // A CSV with a byte-order mark, so Excel reads accented text correctly. A field holding a comma, a quote
    // or a line break is quoted, and a cell starting with =, +, - or @ gets a leading apostrophe so it can
    // never run as a spreadsheet formula. A null cell is empty.
    ExportFile BuildCsv(string fileName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows);

    // A zip holding the given files, in the order given, each under its own file name.
    ExportFile BuildZip(string fileName, IEnumerable<ExportFile> files, CancellationToken cancellationToken = default);
}
