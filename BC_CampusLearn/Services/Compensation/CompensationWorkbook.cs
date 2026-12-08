using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using BC_CampusLearn.Services.Tutors;
using static BC_CampusLearn.Pages.Administrator.Admin.CompensationModel;

namespace BC_CampusLearn.Services.Compensation;

// A native Excel workbook, with no server-side Excel installation required.
public static class CompensationWorkbook
{
    private const int AmountStyle = 1;
    private const int HashTotalStyle = 2;
    private const int FullHashTotalStyle = 3;
    private const int FullHashNumberFormat = 164;
    private const int PaymentHeadingRow = 4;
    private const long OwnAccountNumber = 62091935993;
    private const long HashModulus = 1_000_000_000_000;
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static byte[] Create(DateOnly periodEnd, IReadOnlyList<TutorEarnings> tutors, DateOnly paymentDate,
        bool fullHash = false)
    {
        var summary = new List<XElement>
        {
            Row(1, Text("BInSol - U ver 1.00")),
            Row(2, Text(paymentDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture))),
            Row(3, Text(OwnAccountNumber.ToString(CultureInfo.InvariantCulture)), HashTotalCell(tutors, fullHash))
        };
        string[] paymentHeaders = ["RECIPIENT NAME", "RECIPIENT ACCOUNT", "RECIPIENT ACCOUNT TYPE",
            "BRANCHCODE", "AMOUNT", "OWN REFERENCE", "RECIPIENT REFERENCE", "EMAIL 1 NOTIFY",
            "EMAIL 1 ADDRESS", "EMAIL 1 SUBJECT"];
        summary.Add(Row(PaymentHeadingRow, Headers(paymentHeaders)));
        string recipientReference = $"BC TUTOR FEE {periodEnd.ToString("MM-yyyy", CultureInfo.InvariantCulture)}";
        int row = PaymentHeadingRow + 1;
        foreach (var tutor in tutors)
        {
            string name = tutor.Name.ToUpperInvariant();
            decimal amount = tutor.Earnings ?? throw new InvalidOperationException("Every exported tutor must have a payment amount.");
            summary.Add(Row(row++, Text(name), Text(tutor.BankingDetails?.RecipientAccountNumber ?? ""),
                AccountTypeCode(tutor.BankingDetails?.AccountType), Text(tutor.BankingDetails?.BranchCode ?? ""),
                Number(amount, AmountStyle), Text(name), Text(recipientReference),
                Text("YES"), Text(tutor.Email), Text(name)));
        }
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
            Write(zip, "[Content_Types].xml", new XElement(ct + "Types",
                new XElement(ct + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(ct + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                ContentType(ct, "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"),
                ContentType(ct, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"),
                ContentType(ct, "/xl/worksheets/sheet1.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
            Write(zip, "_rels/.rels", Relationships(("rId1", "officeDocument", "xl/workbook.xml")));
            Write(zip, "xl/workbook.xml", new XElement(S + "workbook", new XAttribute(XNamespace.Xmlns + "r", R),
                new XElement(S + "sheets", Sheet("Tutor earnings", 1)),
                new XElement(S + "calcPr", new XAttribute("fullCalcOnLoad", "1"))));
            Write(zip, "xl/_rels/workbook.xml.rels", Relationships(
                ("rId1", "worksheet", "worksheets/sheet1.xml"), ("rId2", "styles", "styles.xml")));
            Write(zip, "xl/styles.xml", Styles());
            Write(zip, "xl/worksheets/sheet1.xml", Worksheet(summary, [22, 20, 25, 13, 12, 22, 23, 18, 29, 21]));
        }
        return output.ToArray();
    }

    private static XElement AccountTypeCode(string? accountType) => TutorAccountTypes.Normalize(accountType) switch
    {
        TutorAccountTypes.Current => Number(1),
        TutorAccountTypes.Savings => Number(2),
        TutorAccountTypes.Transmission => Number(3),
        _ => Text("")
    };

    private static XElement HashTotalCell(IReadOnlyList<TutorEarnings> tutors, bool fullHash)
    {
        string modulus = HashModulus.ToString(CultureInfo.InvariantCulture);
        string formula = $"MOD(--A3,{modulus})";
        if (tutors.Count > 0)
        {
            string accounts = $"B{PaymentHeadingRow + 1}:B{PaymentHeadingRow + tutors.Count}";
            // Require a nonzero digit string in every payment row. RIGHT keeps long account identifiers exact.
            string nonDigits = accounts;
            foreach (char digit in "0123456789")
                nonDigits = $"SUBSTITUTE({nonDigits},\"{digit}\",\"\")";

            string validCount = $"SUMPRODUCT(--(LEN({nonDigits})=0),--(LEN(SUBSTITUTE({accounts},\"0\",\"\"))>0))";
            string hash = $"MOD(--A3+SUMPRODUCT(--RIGHT({accounts},12)),{modulus})";
            formula = $"IFERROR(IF({validCount}=ROWS({accounts}),{hash},\"\"),\"\")";
        }

        long? cachedHash = CalculateHashTotal(tutors);
        var cell = new XElement(S + "c", new XAttribute("s", fullHash ? FullHashTotalStyle : HashTotalStyle),
            new XElement(S + "f", formula),
            new XElement(S + "v", cachedHash?.ToString(CultureInfo.InvariantCulture) ?? ""));
        if (!cachedHash.HasValue)
            cell.SetAttributeValue("t", "str");
        return cell;
    }

    private static long? CalculateHashTotal(IReadOnlyList<TutorEarnings> tutors)
    {
        BigInteger total = OwnAccountNumber;
        foreach (var tutor in tutors)
        {
            if (!BigInteger.TryParse(tutor.BankingDetails?.RecipientAccountNumber,
                NumberStyles.None, CultureInfo.InvariantCulture, out var accountNumber) ||
                accountNumber.IsZero)
            {
                return null;
            }

            total += accountNumber;
        }

        return (long)(total % HashModulus);
    }

    private static XElement Text(string value) => new(S + "c", new XAttribute("t", "inlineStr"),
        new XAttribute("s", "0"), new XElement(S + "is", new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"),
            new string(value.Where(System.Xml.XmlConvert.IsXmlChar).ToArray()))));
    private static XElement Number(decimal value, int style = 0) => new(S + "c", new XAttribute("s", style),
        new XElement(S + "v", value.ToString(CultureInfo.InvariantCulture)));
    private static XElement[] Headers(params string[] labels) => labels.Select(label => Text(label)).ToArray();
    private static XElement Row(int index, params XElement[] cells)
    {
        for (int column = 0; column < cells.Length; column++)
            cells[column].SetAttributeValue("r", $"{(char)('A' + column)}{index}");
        return new XElement(S + "row", new XAttribute("r", index), cells);
    }
    private static XElement Sheet(string name, int id) => new(S + "sheet", new XAttribute("name", name),
        new XAttribute("sheetId", id), new XAttribute(R + "id", $"rId{id}"));
    private static XElement ContentType(XNamespace ns, string part, string type) => new(ns + "Override",
        new XAttribute("PartName", part), new XAttribute("ContentType", type));
    private static XElement Relationships(params (string Id, string Type, string Target)[] items)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/package/2006/relationships";
        return new XElement(ns + "Relationships", items.Select(item => new XElement(ns + "Relationship",
            new XAttribute("Id", item.Id), new XAttribute("Type", R.NamespaceName + "/" + item.Type), new XAttribute("Target", item.Target))));
    }
    private static XElement Worksheet(List<XElement> rows, double[] widths) => new(S + "worksheet",
        new XElement(S + "cols", widths.Select((width, index) => new XElement(S + "col",
            new XAttribute("min", index + 1), new XAttribute("max", index + 1), new XAttribute("width", width), new XAttribute("customWidth", "1")))),
        new XElement(S + "sheetData", rows),
        new XElement(S + "pageSetup", new XAttribute("orientation", "landscape"), new XAttribute("paperSize", "9")));

    private static XElement Styles()
    {
        XElement Xf(int numberFormat) => new(S + "xf", new XAttribute("fontId", "0"),
            new XAttribute("fillId", "0"), new XAttribute("borderId", "0"), new XAttribute("numFmtId", numberFormat),
            new XAttribute("xfId", "0"), new XAttribute("applyNumberFormat", "1"), new XAttribute("applyFont", "1"), new XAttribute("applyFill", "1"));
        return new XElement(S + "styleSheet",
            new XElement(S + "numFmts", new XAttribute("count", "1"),
                new XElement(S + "numFmt", new XAttribute("numFmtId", FullHashNumberFormat),
                    new XAttribute("formatCode", "000000000000"))),
            new XElement(S + "fonts", new XAttribute("count", "1"),
                new XElement(S + "font", new XElement(S + "sz", new XAttribute("val", "11")), new XElement(S + "name", new XAttribute("val", "Calibri")))),
            new XElement(S + "fills", new XAttribute("count", "2"),
                new XElement(S + "fill", new XElement(S + "patternFill", new XAttribute("patternType", "none"))),
                new XElement(S + "fill", new XElement(S + "patternFill", new XAttribute("patternType", "gray125")))),
            new XElement(S + "borders", new XAttribute("count", "1"), new XElement(S + "border", new XElement(S + "left"), new XElement(S + "right"), new XElement(S + "top"), new XElement(S + "bottom"), new XElement(S + "diagonal"))),
            new XElement(S + "cellStyleXfs", new XAttribute("count", "1"), Xf(0)),
            new XElement(S + "cellXfs", new XAttribute("count", "4"), Xf(0), Xf(4), Xf(11), Xf(FullHashNumberFormat)),
            new XElement(S + "cellStyles", new XAttribute("count", "1"), new XElement(S + "cellStyle", new XAttribute("name", "Normal"), new XAttribute("xfId", "0"), new XAttribute("builtinId", "0"))));
    }
    private static void Write(ZipArchive zip, string path, XElement root)
    {
        using var stream = zip.CreateEntry(path, CompressionLevel.Fastest).Open();
        new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root).Save(stream);
    }
}
