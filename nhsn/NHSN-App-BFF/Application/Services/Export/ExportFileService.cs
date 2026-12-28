using System.IO.Compression;
using System.Text;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Export;

// The one place CSV and zip downloads are built, so every page that offers a download escapes and guards
// its cells the same way. Holds no state.
public sealed class ExportFileService : IExportFileService
{
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);

    public ExportFile BuildCsv(string fileName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, Utf8WithBom, leaveOpen: true))
        {
            WriteRow(writer, headers);
            foreach (var row in rows)
            {
                WriteRow(writer, row);
            }
        }

        return new ExportFile(stream.ToArray(), NhsnAppConstants.ContentTypes.Csv, fileName);
    }

    public ExportFile BuildZip(string fileName, IEnumerable<ExportFile> files, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var entryStream = archive.CreateEntry(file.FileName, CompressionLevel.Optimal).Open();
                entryStream.Write(file.Content);
            }
        }

        return new ExportFile(stream.ToArray(), NhsnAppConstants.ContentTypes.Zip, fileName);
    }

    private static void WriteRow(StreamWriter writer, IEnumerable<string?> fields)
    {
        writer.Write(string.Join(NhsnAppConstants.CsvFormat.Separator, fields.Select(Field)));
        writer.Write(NhsnAppConstants.CsvFormat.LineEnding);
    }

    private static string Field(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (NhsnAppConstants.CsvFormat.FormulaTriggers.Contains(value[0]))
        {
            value = NhsnAppConstants.CsvFormat.FormulaGuard + value;
        }

        if (value.AsSpan().IndexOfAny(NhsnAppConstants.CsvFormat.SpecialCharacters.AsSpan()) < 0)
        {
            return value;
        }

        var quote = NhsnAppConstants.CsvFormat.Quote.ToString();
        return quote + value.Replace(quote, quote + quote) + quote;
    }
}
