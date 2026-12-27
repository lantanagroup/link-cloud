using System.IO.Compression;
using System.Xml.Linq;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reference;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;

public static class HslocCodeSheet
{
    public static bool Replace(ZipArchive archive, IReadOnlyList<HslocCode> codes)
    {
        var entryName = XlsxWorkbookParts.FindWorksheetEntryName(archive, NhsnAppConstants.HslocCodesSheet);
        var sheet = entryName is null ? null : XlsxWorkbookParts.Load(archive, entryName);
        var sheetData = sheet?.Root?.Element(XlsxWorkbookParts.Main + "sheetData");
        if (sheet is null || sheetData is null)
        {
            return false;
        }

        foreach (var row in sheetData.Elements(XlsxWorkbookParts.Main + "row").Where(row => (string?)row.Attribute("r") != "1").ToList())
        {
            row.Remove();
        }

        var rowNumber = 1;
        foreach (var code in codes.OrderBy(code => code.Code, StringComparer.Ordinal))
        {
            rowNumber++;
            sheetData.Add(new XElement(XlsxWorkbookParts.Main + "row",
                new XAttribute("r", rowNumber),
                TextCell("A", rowNumber, code.Code),
                TextCell("B", rowNumber, code.Display),
                TextCell("C", rowNumber, code.CdcLabel ?? string.Empty)));
        }

        sheet.Root!.Element(XlsxWorkbookParts.Main + "dimension")?.SetAttributeValue("ref", $"A1:C{rowNumber}");
        XlsxWorkbookParts.Save(archive, entryName!, sheet);
        return true;
    }

    private static XElement TextCell(string column, int row, string text)
    {
        var cell = new XElement(XlsxWorkbookParts.Main + "c", new XAttribute("r", $"{column}{row}"));
        XlsxWorkbookParts.SetInlineText(cell, text);
        return cell;
    }
}
