using System.IO.Compression;
using System.Xml.Linq;
using static LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets.XlsxConstants;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;

public static class XlsxSheetPruner
{
    public static bool KeepOnly(ZipArchive archive, IReadOnlyCollection<string> keep)
    {
        var workbook = XlsxWorkbookParts.Load(archive, Entries.Workbook);
        var rels = XlsxWorkbookParts.Load(archive, Entries.WorkbookRelationships);
        var contentTypes = XlsxWorkbookParts.Load(archive, Entries.ContentTypes);
        var sheetsElement = workbook?.Root?.Element(Elements.Sheets);
        if (workbook is null || rels is null || contentTypes is null || sheetsElement is null)
        {
            return false;
        }

        var sheets = sheetsElement.Elements(Elements.Sheet).ToList();
        var kept = sheets.Where(sheet => keep.Contains((string?)sheet.Attribute(Attributes.Name) ?? string.Empty, StringComparer.OrdinalIgnoreCase)).ToList();
        if (kept.Count == 0)
        {
            return false;
        }

        var removed = sheets.Except(kept).ToList();
        var oldIndexByNewIndex = kept.Select(sheet => sheets.IndexOf(sheet)).ToList();
        var removedNames = removed.Select(sheet => (string)sheet.Attribute(Attributes.Name)!).ToList();

        foreach (var sheet in removed)
        {
            var relationship = FindRelationship(rels, (string?)sheet.Attribute(Attributes.RelationshipId));
            if (relationship is not null)
            {
                DeletePartWithRelated(archive, contentTypes, XlsxWorkbookParts.ResolveTarget(Entries.PartsDirectory, (string)relationship.Attribute(Attributes.Target)!));
                relationship.Remove();
            }

            sheet.Remove();
        }

        foreach (var calcChain in rels.Root!.Elements(Elements.Relationship)
                     .Where(rel => (string?)rel.Attribute(Attributes.Type) == RelationshipTypes.CalcChain).ToList())
        {
            DeletePart(archive, contentTypes, XlsxWorkbookParts.ResolveTarget(Entries.PartsDirectory, (string)calcChain.Attribute(Attributes.Target)!));
            calcChain.Remove();
        }

        FixDefinedNames(workbook, removedNames, oldIndexByNewIndex);
        var first = kept.FirstOrDefault(sheet => (string?)sheet.Attribute(Attributes.State) is null or Values.Visible) ?? kept[0];
        Select(archive, workbook, rels, kept, first);

        XlsxWorkbookParts.Save(archive, Entries.Workbook, workbook);
        XlsxWorkbookParts.Save(archive, Entries.WorkbookRelationships, rels);
        XlsxWorkbookParts.Save(archive, Entries.ContentTypes, contentTypes);
        return true;
    }

    private static void FixDefinedNames(XDocument workbook, IReadOnlyList<string> removedNames, List<int> oldIndexByNewIndex)
    {
        var definedNames = workbook.Root!.Element(Elements.DefinedNames);
        if (definedNames is null)
        {
            return;
        }

        foreach (var name in definedNames.Elements(Elements.DefinedName).ToList())
        {
            if (removedNames.Any(sheetName => ReferencesSheet(name.Value, sheetName)))
            {
                name.Remove();
                continue;
            }

            if (int.TryParse((string?)name.Attribute(Attributes.LocalSheetId), out var oldIndex))
            {
                var newIndex = oldIndexByNewIndex.IndexOf(oldIndex);
                if (newIndex < 0)
                {
                    name.Remove();
                    continue;
                }

                name.SetAttributeValue(Attributes.LocalSheetId, newIndex);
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
        var workbook = XlsxWorkbookParts.Load(archive, Entries.Workbook);
        var rels = XlsxWorkbookParts.Load(archive, Entries.WorkbookRelationships);
        var sheets = workbook?.Root?.Element(Elements.Sheets)?.Elements(Elements.Sheet).ToList();
        var selected = sheets?.FirstOrDefault(sheet => string.Equals((string?)sheet.Attribute(Attributes.Name), tabName, StringComparison.OrdinalIgnoreCase));
        if (workbook is null || rels is null || sheets is null || selected is null)
        {
            return false;
        }

        Select(archive, workbook, rels, sheets, selected);
        XlsxWorkbookParts.Save(archive, Entries.Workbook, workbook);
        return true;
    }

    private static void Select(ZipArchive archive, XDocument workbook, XDocument rels, IReadOnlyList<XElement> sheets, XElement selected)
    {
        foreach (var view in workbook.Descendants(Elements.WorkbookView))
        {
            var activeTab = sheets.ToList().IndexOf(selected);
            view.SetAttributeValue(Attributes.ActiveTab, activeTab == 0 ? null : activeTab);
            view.SetAttributeValue(Attributes.FirstSheet, null);
        }

        foreach (var sheet in sheets)
        {
            var target = FindRelationship(rels, (string?)sheet.Attribute(Attributes.RelationshipId))?.Attribute(Attributes.Target)?.Value;
            if (target is null)
            {
                continue;
            }

            var entryName = XlsxWorkbookParts.ResolveTarget(Entries.PartsDirectory, target);
            var part = XlsxWorkbookParts.Load(archive, entryName);
            if (part is null)
            {
                continue;
            }

            foreach (var sheetView in part.Descendants(Elements.SheetView))
            {
                sheetView.SetAttributeValue(Attributes.TabSelected, ReferenceEquals(sheet, selected) ? Values.Selected : null);
            }

            XlsxWorkbookParts.Save(archive, entryName, part);
        }
    }

    private static XElement? FindRelationship(XDocument rels, string? relationshipId) =>
        rels.Root!.Elements(Elements.Relationship).FirstOrDefault(rel => (string?)rel.Attribute(Attributes.Id) == relationshipId);

    private static void DeletePartWithRelated(ZipArchive archive, XDocument contentTypes, string entryName)
    {
        var relsEntryName = XlsxWorkbookParts.RelationshipsEntryFor(entryName);
        var partRels = XlsxWorkbookParts.Load(archive, relsEntryName);
        if (partRels is not null)
        {
            var directory = entryName[..(entryName.LastIndexOf('/') + 1)];
            foreach (var relationship in partRels.Root!.Elements(Elements.Relationship))
            {
                if ((string?)relationship.Attribute(Attributes.TargetMode) == Values.External)
                {
                    continue;
                }

                DeletePart(archive, contentTypes, XlsxWorkbookParts.ResolveTarget(directory, (string)relationship.Attribute(Attributes.Target)!));
            }

            archive.GetEntry(relsEntryName)?.Delete();
        }

        DeletePart(archive, contentTypes, entryName);
    }

    private static void DeletePart(ZipArchive archive, XDocument contentTypes, string entryName)
    {
        archive.GetEntry(entryName)?.Delete();
        contentTypes.Root!.Elements(Elements.Override)
            .Where(item => string.Equals((string?)item.Attribute(Attributes.PartName), "/" + entryName, StringComparison.OrdinalIgnoreCase))
            .Remove();
    }
}
