using System.IO.Compression;
using System.Xml.Linq;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;

public static class XlsxWorkbookParts
{
    public static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";

    private const string WorkbookEntry = "xl/workbook.xml";
    private const string WorkbookRelationshipsEntry = "xl/_rels/workbook.xml.rels";
    private const string SharedStringsEntry = "xl/sharedStrings.xml";

    public static string? FindWorksheetEntryName(ZipArchive archive, string sheetName)
    {
        var workbook = Load(archive, WorkbookEntry);
        var rels = Load(archive, WorkbookRelationshipsEntry);
        if (workbook is null || rels is null)
        {
            return null;
        }

        var relationshipId = workbook.Descendants(Main + "sheet")
            .FirstOrDefault(sheet => string.Equals((string?)sheet.Attribute("name"), sheetName, StringComparison.OrdinalIgnoreCase))
            ?.Attribute(OfficeRelationships + "id")?.Value;
        if (relationshipId is null)
        {
            return null;
        }

        var target = rels.Descendants(PackageRelationships + "Relationship")
            .FirstOrDefault(rel => (string?)rel.Attribute("Id") == relationshipId)
            ?.Attribute("Target")?.Value;
        if (target is null)
        {
            return null;
        }

        return target.StartsWith('/') ? target.TrimStart('/') : $"xl/{target}";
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
        Load(archive, SharedStringsEntry)?.Root?.Elements(Main + "si")
            .Select(item => string.Concat(item.Descendants(Main + "t").Select(text => text.Value)))
            .ToList()
        ?? [];

    public static string CellText(XElement cell, IReadOnlyList<string> sharedStrings)
    {
        var type = (string?)cell.Attribute("t");
        if (type == "inlineStr")
        {
            return string.Concat(cell.Descendants(Main + "t").Select(text => text.Value));
        }

        var value = cell.Element(Main + "v")?.Value ?? string.Empty;
        return type == "s" && int.TryParse(value, out var index) && index >= 0 && index < sharedStrings.Count
            ? sharedStrings[index]
            : value;
    }

    public static void SetInlineText(XElement cell, string text)
    {
        cell.SetAttributeValue("t", "inlineStr");
        cell.Elements(Main + "v").Remove();
        cell.Elements(Main + "is").Remove();
        cell.Add(new XElement(Main + "is",
            new XElement(Main + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), XmlSafe(text))));
    }

    private static string XmlSafe(string value) =>
        new(value.Where(System.Xml.XmlConvert.IsXmlChar).ToArray());
}
