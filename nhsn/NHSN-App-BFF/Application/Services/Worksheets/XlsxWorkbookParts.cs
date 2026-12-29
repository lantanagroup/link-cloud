using System.IO.Compression;
using System.Xml.Linq;
using static LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets.XlsxConstants;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;

public static class XlsxWorkbookParts
{
    public static string? FindWorksheetEntryName(ZipArchive archive, string sheetName)
    {
        var workbook = Load(archive, Entries.Workbook);
        var rels = Load(archive, Entries.WorkbookRelationships);
        if (workbook is null || rels is null)
        {
            return null;
        }

        var relationshipId = workbook.Descendants(Elements.Sheet)
            .FirstOrDefault(sheet => string.Equals((string?)sheet.Attribute(Attributes.Name), sheetName, StringComparison.OrdinalIgnoreCase))
            ?.Attribute(Attributes.RelationshipId)?.Value;
        if (relationshipId is null)
        {
            return null;
        }

        var target = rels.Descendants(Elements.Relationship)
            .FirstOrDefault(rel => (string?)rel.Attribute(Attributes.Id) == relationshipId)
            ?.Attribute(Attributes.Target)?.Value;
        return target is null ? null : ResolveTarget(Entries.PartsDirectory, target);
    }

    public static XDocument? Load(ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntry(entryName);
        if (entry is null)
        {
            return null;
        }

        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    public static void Save(ZipArchive archive, string entryName, XDocument document)
    {
        archive.GetEntry(entryName)?.Delete();
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        document.Save(stream);
    }

    public static IReadOnlyList<string> LoadSharedStrings(ZipArchive archive) =>
        Load(archive, Entries.SharedStrings)?.Root?.Elements(Elements.SharedStringItem)
            .Select(item => string.Concat(item.Descendants(Elements.Text).Select(text => text.Value)))
            .ToList()
        ?? [];

    // A sheet's cells keyed by their A1 address; the first wins if the sheet repeats one.
    public static Dictionary<string, XElement> CellsByAddress(XDocument sheet) =>
        sheet.Descendants(Elements.Cell)
            .Where(cell => cell.Attribute(Attributes.CellReference) is not null)
            .GroupBy(cell => (string)cell.Attribute(Attributes.CellReference)!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

    public static string CellText(XElement cell, IReadOnlyList<string> sharedStrings)
    {
        var type = (string?)cell.Attribute(Attributes.CellType);
        if (type == Values.InlineString)
        {
            return string.Concat(cell.Descendants(Elements.Text).Select(text => text.Value));
        }

        var value = cell.Element(Elements.Value)?.Value ?? string.Empty;
        return type == Values.SharedString && int.TryParse(value, out var index) && index >= 0 && index < sharedStrings.Count
            ? sharedStrings[index]
            : value;
    }

    public static void SetInlineText(XElement cell, string text)
    {
        cell.SetAttributeValue(Attributes.CellType, Values.InlineString);
        cell.Elements(Elements.Value).Remove();
        cell.Elements(Elements.InlineString).Remove();
        cell.Add(new XElement(Elements.InlineString,
            new XElement(Elements.Text, new XAttribute(Attributes.XmlSpace, Values.Preserve), XmlSafe(text))));
    }

    // The relationships part that belongs to a part, e.g. xl/worksheets/_rels/sheet1.xml.rels.
    public static string RelationshipsEntryFor(string entryName)
    {
        var slash = entryName.LastIndexOf('/');
        return $"{entryName[..(slash + 1)]}{Entries.RelationshipsDirectory}{entryName[(slash + 1)..]}{Entries.RelationshipsExtension}";
    }

    // Resolves a relationship Target against the directory of the part that names it.
    public static string ResolveTarget(string directory, string target)
    {
        if (target.StartsWith('/'))
        {
            return target.TrimStart('/');
        }

        var segments = directory.TrimEnd('/').Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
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

    private static string XmlSafe(string value) =>
        new(value.Where(System.Xml.XmlConvert.IsXmlChar).ToArray());
}
