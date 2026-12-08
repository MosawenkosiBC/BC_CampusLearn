using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace BC_CampusLearn.Services.Applications;

public static class ApplicationWorkbook
{
    private const string SpreadsheetContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static readonly XNamespace S =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static string ContentType => SpreadsheetContentType;

    public static byte[] CreateSeniorTutorApplications(
        IReadOnlyList<SeniorTutorApplicationExportRow> applications)
    {
        string[] headers =
        [
            "Tutor", "Programme", "Average", "Year of study", "Yes/No", "Comment"
        ];
        double[] widths = [28, 40, 13, 18, 14, 60];
        var rows = applications.Select(application => new ExportRow(
            application.Tutor,
            application.Programme,
            application.Average,
            application.YearOfStudy,
            null,
            application.Decision,
            application.Comment)).ToList();

        return Create(
            "Senior Tutor application shortlisting",
            "Senior Tutor applications",
            headers,
            widths,
            rows,
            includeModules: false);
    }

    public static byte[] CreateTutorApplications(
        string stage,
        IReadOnlyList<TutorApplicationExportRow> applications)
    {
        string normalizedStage = stage.Equals("interview", StringComparison.OrdinalIgnoreCase)
            ? "Interview"
            : "Shortlist";
        string[] headers =
        [
            "Tutor", "Programme", "Average", "Year of study", "Modules", "Yes/No", "Comment"
        ];
        double[] widths = [28, 40, 13, 18, 34, 14, 60];
        var rows = applications.Select(application => new ExportRow(
            application.Tutor,
            application.Programme,
            application.Average,
            application.YearOfStudy,
            application.Modules,
            application.Decision,
            application.Comment)).ToList();

        return Create(
            $"Tutor application {normalizedStage.ToLowerInvariant()}",
            normalizedStage,
            headers,
            widths,
            rows,
            includeModules: true);
    }

    private static byte[] Create(
        string title,
        string sheetName,
        string[] headers,
        double[] widths,
        IReadOnlyList<ExportRow> applications,
        bool includeModules)
    {
        int lastColumn = headers.Length;
        string lastColumnName = ColumnName(lastColumn);
        int lastRow = Math.Max(3, applications.Count + 3);
        var rows = new List<XElement>
        {
            Row(1, Title(title, $"A1")),
            Row(3, headers.Select((header, index) =>
                Text(header, 2, $"{ColumnName(index + 1)}3")).ToArray())
        };

        for (int index = 0; index < applications.Count; index++)
        {
            ExportRow application = applications[index];
            int rowNumber = index + 4;
            int textStyle = index % 2 == 0 ? 3 : 6;
            int numberStyle = index % 2 == 0 ? 5 : 4;
            var cells = new List<XElement>
            {
                Text(application.Tutor, textStyle, $"A{rowNumber}"),
                Text(application.Programme, textStyle, $"B{rowNumber}"),
                Number(application.Average, numberStyle, $"C{rowNumber}"),
                Number(application.YearOfStudy, textStyle, $"D{rowNumber}")
            };
            if (includeModules)
            {
                cells.Add(Text(application.Modules ?? string.Empty, textStyle,
                    $"E{rowNumber}"));
            }
            int rowDecisionColumn = includeModules ? 6 : 5;
            cells.Add(Text(application.Decision ?? string.Empty, textStyle,
                $"{ColumnName(rowDecisionColumn)}{rowNumber}"));
            cells.Add(Text(application.Comment ?? string.Empty, textStyle,
                $"{ColumnName(rowDecisionColumn + 1)}{rowNumber}"));
            rows.Add(Row(rowNumber, cells.ToArray()));
        }

        int decisionColumnIndex = includeModules ? 6 : 5;
        string decisionColumn = ColumnName(decisionColumnIndex);
        string decisionRange = $"{decisionColumn}4:{decisionColumn}{Math.Max(4, lastRow)}";

        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
            Write(zip, "[Content_Types].xml", new XElement(ct + "Types",
                new XElement(ct + "Default",
                    new XAttribute("Extension", "rels"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(ct + "Default",
                    new XAttribute("Extension", "xml"),
                    new XAttribute("ContentType", "application/xml")),
                ContentTypeOverride(ct, "/xl/workbook.xml",
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"),
                ContentTypeOverride(ct, "/xl/styles.xml",
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"),
                ContentTypeOverride(ct, "/xl/worksheets/sheet1.xml",
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
            Write(zip, "_rels/.rels",
                Relationships(("rId1", "officeDocument", "xl/workbook.xml")));
            Write(zip, "xl/workbook.xml", new XElement(S + "workbook",
                new XAttribute(XNamespace.Xmlns + "r", R),
                new XElement(S + "bookViews", new XElement(S + "workbookView")),
                new XElement(S + "sheets", Sheet(sheetName, 1)),
                new XElement(S + "calcPr", new XAttribute("fullCalcOnLoad", "1"))));
            Write(zip, "xl/_rels/workbook.xml.rels", Relationships(
                ("rId1", "worksheet", "worksheets/sheet1.xml"),
                ("rId2", "styles", "styles.xml")));
            Write(zip, "xl/styles.xml", Styles());
            Write(zip, "xl/worksheets/sheet1.xml", Worksheet(
                rows,
                widths,
                $"A3:{lastColumnName}{lastRow}",
                $"A1:{lastColumnName}1",
                decisionRange));
        }

        return output.ToArray();
    }

    private static XElement Worksheet(
        IReadOnlyList<XElement> rows,
        IReadOnlyList<double> widths,
        string autoFilterRange,
        string titleRange,
        string decisionRange) => new(S + "worksheet",
            new XElement(S + "sheetViews",
                new XElement(S + "sheetView",
                    new XAttribute("workbookViewId", "0"),
                    new XAttribute("showGridLines", "1"),
                    new XElement(S + "pane",
                        new XAttribute("ySplit", "3"),
                        new XAttribute("topLeftCell", "A4"),
                        new XAttribute("activePane", "bottomLeft"),
                        new XAttribute("state", "frozen")))),
            new XElement(S + "cols", widths.Select((width, index) =>
                new XElement(S + "col",
                    new XAttribute("min", index + 1),
                    new XAttribute("max", index + 1),
                    new XAttribute("width", width),
                    new XAttribute("customWidth", "1")))),
            new XElement(S + "sheetData", rows),
            new XElement(S + "autoFilter", new XAttribute("ref", autoFilterRange)),
            new XElement(S + "mergeCells", new XAttribute("count", "1"),
                new XElement(S + "mergeCell", new XAttribute("ref", titleRange))),
            new XElement(S + "conditionalFormatting", new XAttribute("sqref", decisionRange),
                ConditionalRule(0, 1, "Yes"),
                ConditionalRule(1, 2, "No"),
                ConditionalRule(2, 3, "Maybe")),
            new XElement(S + "dataValidations", new XAttribute("count", "1"),
                new XElement(S + "dataValidation",
                    new XAttribute("type", "list"),
                    new XAttribute("allowBlank", "1"),
                    new XAttribute("showErrorMessage", "1"),
                    new XAttribute("errorTitle", "Choose a decision"),
                    new XAttribute("error", "Select Yes, No or Maybe."),
                    new XAttribute("sqref", decisionRange),
                    new XElement(S + "formula1", "\"Yes,No,Maybe\""))),
            new XElement(S + "pageMargins",
                new XAttribute("left", ".25"), new XAttribute("right", ".25"),
                new XAttribute("top", ".25"), new XAttribute("bottom", ".25"),
                new XAttribute("header", "0"), new XAttribute("footer", "0")),
            new XElement(S + "pageSetup",
                new XAttribute("orientation", "landscape"),
                new XAttribute("paperSize", "9"),
                new XAttribute("fitToWidth", "1"),
                new XAttribute("fitToHeight", "0")));

    private static XElement ConditionalRule(int dxfId, int priority, string value) =>
        new(S + "cfRule",
            new XAttribute("type", "cellIs"),
            new XAttribute("dxfId", dxfId),
            new XAttribute("priority", priority),
            new XAttribute("operator", "equal"),
            new XElement(S + "formula", $"\"{value}\""));

    private static XElement Styles()
    {
        XElement Font(string size, bool bold = false, string? color = null) =>
            new(S + "font",
                bold ? new XElement(S + "b") : null,
                new XElement(S + "sz", new XAttribute("val", size)),
                color is null ? null : new XElement(S + "color", new XAttribute("rgb", color)),
                new XElement(S + "name", new XAttribute("val", "Calibri")),
                new XElement(S + "family", new XAttribute("val", "2")));
        XElement Fill(string color) => new(S + "fill",
            new XElement(S + "patternFill", new XAttribute("patternType", "solid"),
                new XElement(S + "fgColor", new XAttribute("rgb", color)),
                new XElement(S + "bgColor", new XAttribute("indexed", "64"))));
        XElement Border() => new(S + "border",
            new XElement(S + "left"), new XElement(S + "right"),
            new XElement(S + "top"), new XElement(S + "bottom"),
            new XElement(S + "diagonal"));
        XElement Xf(int fontId, int fillId, int numFmtId = 0,
            bool centered = false, bool wrapText = false) =>
            new(S + "xf",
                new XAttribute("fontId", fontId),
                new XAttribute("fillId", fillId),
                new XAttribute("borderId", "0"),
                new XAttribute("numFmtId", numFmtId),
                new XAttribute("xfId", "0"),
                new XAttribute("applyFont", "1"),
                new XAttribute("applyFill", "1"),
                numFmtId == 0 ? null : new XAttribute("applyNumberFormat", "1"),
                centered || wrapText ? new XAttribute("applyAlignment", "1") : null,
                centered || wrapText ? new XElement(S + "alignment",
                    centered ? new XAttribute("horizontal", "center") : null,
                    new XAttribute("vertical", "center"),
                    wrapText ? new XAttribute("wrapText", "1") : null) : null);
        // Excel reads the background RGB for a conditional fill.
        XElement Dxf(string color) => new(S + "dxf", new XElement(S + "fill",
            new XElement(S + "patternFill",
                new XElement(S + "bgColor", new XAttribute("rgb", color)))));

        return new XElement(S + "styleSheet",
            new XElement(S + "numFmts", new XAttribute("count", "1"),
                new XElement(S + "numFmt", new XAttribute("numFmtId", "164"),
                    new XAttribute("formatCode", "0.##"))),
            new XElement(S + "fonts", new XAttribute("count", "3"),
                Font("10"), Font("20"), Font("10", bold: true, color: "FFFFFFFF")),
            new XElement(S + "fills", new XAttribute("count", "4"),
                new XElement(S + "fill", new XElement(S + "patternFill", new XAttribute("patternType", "none"))),
                new XElement(S + "fill", new XElement(S + "patternFill", new XAttribute("patternType", "gray125"))),
                Fill("FF404040"),
                Fill("FFF2F2F2")),
            new XElement(S + "borders", new XAttribute("count", "1"), Border()),
            new XElement(S + "cellStyleXfs", new XAttribute("count", "1"), Xf(0, 0)),
            new XElement(S + "cellXfs", new XAttribute("count", "7"),
                Xf(0, 0), Xf(1, 0), Xf(2, 2, centered: true),
                Xf(0, 3, wrapText: true), Xf(0, 0, 164), Xf(0, 3, 164),
                Xf(0, 0, wrapText: true)),
            new XElement(S + "cellStyles", new XAttribute("count", "1"),
                new XElement(S + "cellStyle", new XAttribute("name", "Normal"),
                    new XAttribute("xfId", "0"), new XAttribute("builtinId", "0"))),
            new XElement(S + "dxfs", new XAttribute("count", "3"),
                Dxf("FF70AD47"), Dxf("FFFF0000"), Dxf("FFFFC000")),
            new XElement(S + "tableStyles", new XAttribute("count", "0"),
                new XAttribute("defaultTableStyle", "TableStyleMedium2"),
                new XAttribute("defaultPivotStyle", "PivotStyleLight16")));
    }

    private static XElement Title(string value, string reference) =>
        Text(value, 1, reference);

    private static XElement Text(string value, int style, string reference) =>
        new(S + "c", new XAttribute("r", reference), new XAttribute("t", "inlineStr"),
            new XAttribute("s", style),
            new XElement(S + "is", new XElement(S + "t",
                new XAttribute(XNamespace.Xml + "space", "preserve"),
                Clean(value))));

    private static XElement Number(decimal value, int style, string reference) =>
        new(S + "c", new XAttribute("r", reference), new XAttribute("s", style),
            new XElement(S + "v", value.ToString(CultureInfo.InvariantCulture)));

    private static XElement Row(int index, params XElement[] cells) =>
        new(S + "row", new XAttribute("r", index), cells);

    private static XElement Sheet(string name, int id) =>
        new(S + "sheet", new XAttribute("name", name),
            new XAttribute("sheetId", id), new XAttribute(R + "id", $"rId{id}"));

    private static XElement ContentTypeOverride(XNamespace ns, string part, string type) =>
        new(ns + "Override", new XAttribute("PartName", part),
            new XAttribute("ContentType", type));

    private static XElement Relationships(
        params (string Id, string Type, string Target)[] items)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/package/2006/relationships";
        return new XElement(ns + "Relationships", items.Select(item =>
            new XElement(ns + "Relationship",
                new XAttribute("Id", item.Id),
                new XAttribute("Type", R.NamespaceName + "/" + item.Type),
                new XAttribute("Target", item.Target))));
    }

    private static string ColumnName(int column)
    {
        string name = string.Empty;
        while (column > 0)
        {
            column--;
            name = (char)('A' + column % 26) + name;
            column /= 26;
        }
        return name;
    }

    private static string Clean(string value) =>
        new(value.Where(System.Xml.XmlConvert.IsXmlChar).ToArray());

    private static void Write(ZipArchive zip, string path, XElement root)
    {
        using Stream stream = zip.CreateEntry(path, CompressionLevel.Fastest).Open();
        new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root).Save(stream);
    }

    private sealed record ExportRow(
        string Tutor,
        string Programme,
        decimal Average,
        int YearOfStudy,
        string? Modules,
        string? Decision,
        string? Comment);
}

public sealed record SeniorTutorApplicationExportRow(
    string Tutor,
    string Programme,
    decimal Average,
    int YearOfStudy,
    string? Decision,
    string? Comment);

public sealed record TutorApplicationExportRow(
    string Tutor,
    string Programme,
    decimal Average,
    int YearOfStudy,
    string Modules,
    string? Decision,
    string? Comment);
