using System.Xml.Linq;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;

// The Open XML names the worksheet code reads and writes in an .xlsx package, kept in one place
// so every reader and writer agrees on them.
public static class XlsxConstants
{
    public static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public static readonly XNamespace OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public static readonly XNamespace PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    public static readonly XNamespace ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";

    // Entry names inside the zip package.
    public static class Entries
    {
        public const string PartsDirectory = "xl/";
        public const string Workbook = "xl/workbook.xml";
        public const string WorkbookRelationships = "xl/_rels/workbook.xml.rels";
        public const string SharedStrings = "xl/sharedStrings.xml";
        public const string ContentTypes = "[Content_Types].xml";
        public const string RelationshipsDirectory = "_rels/";
        public const string RelationshipsExtension = ".rels";
    }

    public static class RelationshipTypes
    {
        public const string CalcChain = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/calcChain";
        public const string Table = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table";
    }

    public static class Elements
    {
        public static readonly XName Sheets = Main + "sheets";
        public static readonly XName Sheet = Main + "sheet";
        public static readonly XName DefinedNames = Main + "definedNames";
        public static readonly XName DefinedName = Main + "definedName";
        public static readonly XName WorkbookView = Main + "workbookView";
        public static readonly XName SheetView = Main + "sheetView";
        public static readonly XName SheetData = Main + "sheetData";
        public static readonly XName Dimension = Main + "dimension";
        public static readonly XName Row = Main + "row";
        public static readonly XName Cell = Main + "c";
        public static readonly XName Formula = Main + "f";
        public static readonly XName Value = Main + "v";
        public static readonly XName InlineString = Main + "is";
        public static readonly XName Text = Main + "t";
        public static readonly XName SharedStringItem = Main + "si";
        public static readonly XName TableColumn = Main + "tableColumn";
        public static readonly XName Relationship = PackageRelationships + "Relationship";
        public static readonly XName Override = ContentTypes + "Override";
    }

    public static class Attributes
    {
        public const string Name = "name";
        public const string State = "state";
        public const string LocalSheetId = "localSheetId";
        public const string ActiveTab = "activeTab";
        public const string FirstSheet = "firstSheet";
        public const string TabSelected = "tabSelected";
        public const string CellType = "t";
        public const string CellReference = "r";
        public const string RowNumber = "r";
        public const string Reference = "ref";
        public const string HeaderRowCount = "headerRowCount";
        public const string Id = "Id";
        public const string Target = "Target";
        public const string Type = "Type";
        public const string TargetMode = "TargetMode";
        public const string PartName = "PartName";
        public static readonly XName RelationshipId = OfficeRelationships + "id";
        public static readonly XName XmlSpace = XNamespace.Xml + "space";
    }

    public static class Values
    {
        public const string InlineString = "inlineStr";
        public const string SharedString = "s";
        public const string Visible = "visible";
        public const string External = "External";
        public const string Selected = "1";
        public const string NoHeaderRow = "0";
        public const string Preserve = "preserve";
    }
}
