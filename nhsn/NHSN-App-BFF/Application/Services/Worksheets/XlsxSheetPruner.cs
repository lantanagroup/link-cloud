using System.IO.Compression;
using System.Xml.Linq;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;

public static class XlsxSheetPruner
{
    private static readonly XNamespace OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";

    private const string WorkbookEntry = "xl/workbook.xml";
    private const string WorkbookRelationshipsEntry = "xl/_rels/workbook.xml.rels";
    private const string ContentTypesEntry = "[Content_Types].xml";
    private const string CalcChainRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/calcChain";

    public static bool KeepOnly(ZipArchive archive, IReadOnlyCollection<string> keep)
    {
        var workbook = XlsxWorkbookParts.Load(archive, WorkbookEntry);
        var rels = XlsxWorkbookParts.Load(archive, WorkbookRelationshipsEntry);
        var contentTypes = XlsxWorkbookParts.Load(archive, ContentTypesEntry);
        var sheetsElement = workbook?.Root?.Element(XlsxWorkbookParts.Main + "sheets");
        if (workbook is null || rels is null || contentTypes is null || sheetsElement is null)
        {
            return false;
        }

        var sheets = sheetsElement.Elements(XlsxWorkbookParts.Main + "sheet").ToList();
        var kept = sheets.Where(sheet => keep.Contains((string?)sheet.Attribute("name") ?? string.Empty, StringComparer.OrdinalIgnoreCase)).ToList();
        if (kept.Count == 0)
        {
            return false;
        }

        var removed = sheets.Except(kept).ToList();
        var oldIndexByNewIndex = kept.Select(sheet => sheets.IndexOf(sheet)).ToList();
        var removedNames = removed.Select(sheet => (string)sheet.Attribute("name")!).ToList();

        foreach (var sheet in removed)
        {
            var relationshipId = (string?)sheet.Attribute(OfficeRelationships + "id");
            var relationship = rels.Root!.Elements(PackageRelationships + "Relationship")
                .FirstOrDefault(rel => (string?)rel.Attribute("Id") == relationshipId);
            if (relationship is not null)
            {
                DeletePartWithRelated(archive, contentTypes, ResolveTarget("xl/", (string)relationship.Attribute("Target")!));
                relationship.Remove();
            }

            sheet.Remove();
        }

        foreach (var calcChain in rels.Root!.Elements(PackageRelationships + "Relationship")
                     .Where(rel => (string?)rel.Attribute("Type") == CalcChainRelationshipType).ToList())
        {
            DeletePart(archive, contentTypes, ResolveTarget("xl/", (string)calcChain.Attribute("Target")!));
            calcChain.Remove();
        }

        FixDefinedNames(workbook, removedNames, oldIndexByNewIndex);
        var first = kept.FirstOrDefault(sheet => (string?)sheet.Attribute("state") is null or "visible") ?? kept[0];
        Select(archive, workbook, rels, kept, first);

        XlsxWorkbookParts.Save(archive, WorkbookEntry, workbook);
        XlsxWorkbookParts.Save(archive, WorkbookRelationshipsEntry, rels);
        XlsxWorkbookParts.Save(archive, ContentTypesEntry, contentTypes);
        return true;
    }

    private static void FixDefinedNames(XDocument workbook, IReadOnlyList<string> removedNames, List<int> oldIndexByNewIndex)
    {
        var definedNames = workbook.Root!.Element(XlsxWorkbookParts.Main + "definedNames");
        if (definedNames is null)
        {
            return;
        }

        foreach (var name in definedNames.Elements(XlsxWorkbookParts.Main + "definedName").ToList())
        {
            if (removedNames.Any(sheetName => ReferencesSheet(name.Value, sheetName)))
            {
                name.Remove();
                continue;
            }

            if (int.TryParse((string?)name.Attribute("localSheetId"), out var oldIndex))
            {
                var newIndex = oldIndexByNewIndex.IndexOf(oldIndex);
                if (newIndex < 0)
                {
                    name.Remove();
                    continue;
                }

                name.SetAttributeValue("localSheetId", newIndex);
            }
        }

        if (!definedNames.HasElements)
        {
            definedNames.Remove();
        }
    }

    private static bool ReferencesSheet(string formula, string sheetName) =>
        formula.Contains(sheetName + "!", StringComparison.OrdinalIgnoreCase)
        || formula.Contains($"'{sheetName.Replace("'", "''")}'!", StringComparison.OrdinalIgnoreCase);

    public static bool SelectTab(ZipArchive archive, string tabName)
    {
        var workbook = XlsxWorkbookParts.Load(archive, WorkbookEntry);
        var rels = XlsxWorkbookParts.Load(archive, WorkbookRelationshipsEntry);
        var sheets = workbook?.Root?.Element(XlsxWorkbookParts.Main + "sheets")?.Elements(XlsxWorkbookParts.Main + "sheet").ToList();
        var selected = sheets?.FirstOrDefault(sheet => string.Equals((string?)sheet.Attribute("name"), tabName, StringComparison.OrdinalIgnoreCase));
        if (workbook is null || rels is null || sheets is null || selected is null)
        {
            return false;
        }

        Select(archive, workbook, rels, sheets, selected);
        XlsxWorkbookParts.Save(archive, WorkbookEntry, workbook);
        return true;
    }

    private static void Select(ZipArchive archive, XDocument workbook, XDocument rels, IReadOnlyList<XElement> sheets, XElement selected)
    {
        foreach (var view in workbook.Descendants(XlsxWorkbookParts.Main + "workbookView"))
        {
            var activeTab = sheets.ToList().IndexOf(selected);
            view.SetAttributeValue("activeTab", activeTab == 0 ? null : activeTab);
            view.SetAttributeValue("firstSheet", null);
        }

        foreach (var sheet in sheets)
        {
            var relationshipId = (string?)sheet.Attribute(OfficeRelationships + "id");
            var target = rels.Root!.Elements(PackageRelationships + "Relationship")
                .FirstOrDefault(rel => (string?)rel.Attribute("Id") == relationshipId)?.Attribute("Target")?.Value;
            if (target is null)
            {
                continue;
            }

            var entryName = ResolveTarget("xl/", target);
            var part = XlsxWorkbookParts.Load(archive, entryName);
            if (part is null)
            {
                continue;
            }

            foreach (var sheetView in part.Descendants(XlsxWorkbookParts.Main + "sheetView"))
            {
                sheetView.SetAttributeValue("tabSelected", ReferenceEquals(sheet, selected) ? "1" : null);
            }

            XlsxWorkbookParts.Save(archive, entryName, part);
        }
    }

    private static void DeletePartWithRelated(ZipArchive archive, XDocument contentTypes, string entryName)
    {
        var relsEntryName = RelationshipsEntryFor(entryName);
        var partRels = XlsxWorkbookParts.Load(archive, relsEntryName);
        if (partRels is not null)
        {
            var directory = entryName[..(entryName.LastIndexOf('/') + 1)];
            foreach (var relationship in partRels.Root!.Elements(PackageRelationships + "Relationship"))
            {
                if ((string?)relationship.Attribute("TargetMode") == "External")
                {
                    continue;
                }

                DeletePart(archive, contentTypes, ResolveTarget(directory, (string)relationship.Attribute("Target")!));
            }

            archive.GetEntry(relsEntryName)?.Delete();
        }

        DeletePart(archive, contentTypes, entryName);
    }

    private static void DeletePart(ZipArchive archive, XDocument contentTypes, string entryName)
    {
        archive.GetEntry(entryName)?.Delete();
        contentTypes.Root!.Elements(ContentTypes + "Override")
            .Where(item => string.Equals((string?)item.Attribute("PartName"), "/" + entryName, StringComparison.OrdinalIgnoreCase))
            .Remove();
    }

    private static string RelationshipsEntryFor(string entryName)
    {
        var slash = entryName.LastIndexOf('/');
        return $"{entryName[..(slash + 1)]}_rels/{entryName[(slash + 1)..]}.rels";
    }

    private static string ResolveTarget(string directory, string target)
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
}
