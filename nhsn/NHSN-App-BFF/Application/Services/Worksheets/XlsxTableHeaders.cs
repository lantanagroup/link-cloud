using System.IO.Compression;
using System.Xml.Linq;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;

public static class XlsxTableHeaders
{
    private static readonly XNamespace PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string TableRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table";

    public static void Sync(ZipArchive archive, string sheetEntryName, XDocument sheet)
    {
        var slash = sheetEntryName.LastIndexOf('/');
        var directory = sheetEntryName[..slash];
        var rels = XlsxWorkbookParts.Load(archive, $"{directory}/_rels/{sheetEntryName[(slash + 1)..]}.rels");
        if (rels is null)
        {
            return;
        }

        var sharedStrings = XlsxWorkbookParts.LoadSharedStrings(archive);
        var cells = sheet.Descendants(XlsxWorkbookParts.Main + "c")
            .Where(cell => cell.Attribute("r") is not null)
            .GroupBy(cell => (string)cell.Attribute("r")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var relationship in rels.Root!.Elements(PackageRelationships + "Relationship")
                     .Where(rel => (string?)rel.Attribute("Type") == TableRelationshipType))
        {
            var tableEntryName = Resolve(directory, (string)relationship.Attribute("Target")!);
            var table = XlsxWorkbookParts.Load(archive, tableEntryName);
            var reference = (string?)table?.Root?.Attribute("ref");
            if (table is null || reference is null || (string?)table.Root!.Attribute("headerRowCount") == "0")
            {
                continue;
            }

            var start = reference.Split(':')[0];
            var firstColumn = ColumnNumber(new string(start.TakeWhile(char.IsLetter).ToArray()));
            var headerRow = new string(start.SkipWhile(char.IsLetter).ToArray());
            var changed = false;
            var index = 0;
            foreach (var column in table.Descendants(XlsxWorkbookParts.Main + "tableColumn"))
            {
                var address = ColumnLetters(firstColumn + index++) + headerRow;
                if (!cells.TryGetValue(address, out var cell))
                {
                    continue;
                }

                var text = XlsxWorkbookParts.CellText(cell, sharedStrings);
                if (text.Length > 0 && text != (string?)column.Attribute("name"))
                {
                    column.SetAttributeValue("name", text);
                    changed = true;
                }
            }

            if (changed)
            {
                XlsxWorkbookParts.Save(archive, tableEntryName, table);
            }
        }
    }

    private static string Resolve(string directory, string target)
    {
        if (target.StartsWith('/'))
        {
            return target.TrimStart('/');
        }

        var segments = directory.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var segment in target.Split('/'))
        {
            if (segment == "..")
            {
                segments.RemoveAt(segments.Count - 1);
            }
            else if (segment != ".")
            {
                segments.Add(segment);
            }
        }

        return string.Join('/', segments);
    }

    private static int ColumnNumber(string letters) =>
        letters.ToUpperInvariant().Aggregate(0, (number, letter) => number * 26 + (letter - 'A' + 1));

    private static string ColumnLetters(int number)
    {
        var letters = string.Empty;
        while (number > 0)
        {
            var remainder = (number - 1) % 26;
            letters = (char)('A' + remainder) + letters;
            number = (number - 1) / 26;
        }

        return letters;
    }
}
