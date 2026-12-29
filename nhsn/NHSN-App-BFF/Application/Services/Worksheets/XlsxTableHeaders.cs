using System.IO.Compression;
using System.Xml.Linq;
using static LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets.XlsxConstants;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;

public static class XlsxTableHeaders
{
    public static void Sync(ZipArchive archive, string sheetEntryName, XDocument sheet)
    {
        var rels = XlsxWorkbookParts.Load(archive, XlsxWorkbookParts.RelationshipsEntryFor(sheetEntryName));
        if (rels is null)
        {
            return;
        }

        var directory = sheetEntryName[..(sheetEntryName.LastIndexOf('/') + 1)];
        var sharedStrings = XlsxWorkbookParts.LoadSharedStrings(archive);
        var cells = XlsxWorkbookParts.CellsByAddress(sheet);

        foreach (var relationship in rels.Root!.Elements(Elements.Relationship)
                     .Where(rel => (string?)rel.Attribute(Attributes.Type) == RelationshipTypes.Table))
        {
            var tableEntryName = XlsxWorkbookParts.ResolveTarget(directory, (string)relationship.Attribute(Attributes.Target)!);
            var table = XlsxWorkbookParts.Load(archive, tableEntryName);
            var reference = (string?)table?.Root?.Attribute(Attributes.Reference);
            if (table is null || reference is null || (string?)table.Root!.Attribute(Attributes.HeaderRowCount) == Values.NoHeaderRow)
            {
                continue;
            }

            var start = reference.Split(':')[0];
            var firstColumn = ColumnNumber(new string(start.TakeWhile(char.IsLetter).ToArray()));
            var headerRow = new string(start.SkipWhile(char.IsLetter).ToArray());
            var changed = false;
            var index = 0;
            foreach (var column in table.Descendants(Elements.TableColumn))
            {
                var address = ColumnLetters(firstColumn + index++) + headerRow;
                if (!cells.TryGetValue(address, out var cell))
                {
                    continue;
                }

                var text = XlsxWorkbookParts.CellText(cell, sharedStrings);
                if (text.Length > 0 && text != (string?)column.Attribute(Attributes.Name))
                {
                    column.SetAttributeValue(Attributes.Name, text);
                    changed = true;
                }
            }

            if (changed)
            {
                XlsxWorkbookParts.Save(archive, tableEntryName, table);
            }
        }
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
