using System.IO.Compression;
using System.Xml.Linq;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reference;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using static LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets.XlsxConstants;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;

public static class HslocCodeSheet
{
    // The _hslocCodes tab: one header row, then one code per row in columns A to C.
    private const int HeaderRow = 1;
    private const string CodeColumn = "A";
    private const string DisplayColumn = "B";
    private const string CdcLabelColumn = "C";

    public static bool Replace(ZipArchive archive, IReadOnlyList<HslocCode> codes)
    {
        var entryName = XlsxWorkbookParts.FindWorksheetEntryName(archive, NhsnAppConstants.HslocCodesSheet);
        var sheet = entryName is null ? null : XlsxWorkbookParts.Load(archive, entryName);
        var sheetData = sheet?.Root?.Element(Elements.SheetData);
        if (sheet is null || sheetData is null)
        {
            return false;
        }

        var headerRow = HeaderRow.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var row in sheetData.Elements(Elements.Row).Where(row => (string?)row.Attribute(Attributes.RowNumber) != headerRow).ToList())
        {
            row.Remove();
        }

        var rowNumber = HeaderRow;
        foreach (var code in codes.OrderBy(code => code.Code, StringComparer.Ordinal))
        {
            rowNumber++;
            sheetData.Add(new XElement(Elements.Row,
                new XAttribute(Attributes.RowNumber, rowNumber),
                TextCell(CodeColumn, rowNumber, code.Code),
                TextCell(DisplayColumn, rowNumber, code.Display),
                TextCell(CdcLabelColumn, rowNumber, code.CdcLabel ?? string.Empty)));
        }

        sheet.Root!.Element(Elements.Dimension)?.SetAttributeValue(Attributes.Reference, $"{CodeColumn}{HeaderRow}:{CdcLabelColumn}{rowNumber}");
        XlsxWorkbookParts.Save(archive, entryName!, sheet);
        return true;
    }

    private static XElement TextCell(string column, int row, string text)
    {
        var cell = new XElement(Elements.Cell, new XAttribute(Attributes.CellReference, $"{column}{row}"));
        XlsxWorkbookParts.SetInlineText(cell, text);
        return cell;
    }
}
