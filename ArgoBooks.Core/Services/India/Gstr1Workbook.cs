using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ClosedXML.Excel;

namespace ArgoBooks.Core.Services.India;

/// <summary>
/// GSTR-1 or the IFF as the Excel workbook GSTN's offline tool imports: its sheets and headings, a summary in the first three rows,
/// the headings in row 4, and one row for each rate of each document from row 5.
/// </summary>
public static class Gstr1Workbook
{
    /// <summary>The row the headings go in; the offline tool's template keeps the three rows above for its summary.</summary>
    public const int HeadingRow = 4;

    public static string FileName(Gstr1Return ret) => Path.ChangeExtension(Gstr1File.FileName(ret), ".xlsx");

    public static void Save(Gstr1Return ret, Stream stream)
    {
        using var workbook = Build(ret);
        workbook.SaveAs(stream);
    }

    public static XLWorkbook Build(Gstr1Return ret)
    {
        var workbook = new XLWorkbook();
        B2b(workbook, ret);
        if (!ret.IsIff)
        {
            B2cl(workbook, ret);
            B2cs(workbook, ret);
        }

        Cdnr(workbook, ret);
        if (!ret.IsIff)
        {
            Cdnur(workbook, ret);
            Exports(workbook, ret);
            Exempt(workbook, ret);
            Hsn(workbook, "hsn(b2b)", "Summary For HSN(12) - B2B", ret.HsnBusinesses);
            Hsn(workbook, "hsn(b2c)", "Summary For HSN(12) - B2C", ret.HsnConsumers);
            Documents(workbook, ret);
        }

        return workbook;
    }

    private static IXLWorksheet Sheet(XLWorkbook workbook, string name, string title, string[] headings)
    {
        var sheet = workbook.Worksheets.Add(name);
        sheet.Cell(1, 1).Value = title;
        sheet.Cell(1, 1).Style.Font.Bold = true;
        for (int i = 0; i < headings.Length; i++)
        {
            var cell = sheet.Cell(HeadingRow, i + 1);
            cell.Value = headings[i];
            cell.Style.Font.Bold = true;
        }

        return sheet;
    }

    // Row 2 names what row 3 counts or adds up, as the template's summary does.
    private static void Summary(IXLWorksheet sheet, params (int Column, string Label, XLCellValue Value)[] figures)
    {
        foreach (var (column, label, value) in figures)
        {
            sheet.Cell(2, column).Value = label;
            sheet.Cell(3, column).Value = value;
        }
    }

    private static void Row(IXLWorksheet sheet, int row, params XLCellValue[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            sheet.Cell(row, i + 1).Value = values[i];
        }
    }

    private static string Date(DateTime date) => date.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);

    private static string Place(GstState place) => place.PlaceOfSupply;

    private static XLCellValue Money(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static XLCellValue Text(string? text) => text is null ? Blank.Value : (XLCellValue)text;

    private static string InvoiceType(string type) => type switch
    {
        "SEWP" => "SEZ supplies with payment",
        "SEWOP" => "SEZ supplies without payment",
        "DE" => "Deemed Exp",
        _ => "Regular B2B"
    };

    private static void B2b(XLWorkbook workbook, Gstr1Return ret)
    {
        var docs = ret.Documents.Where(d => d.Table is Gstr1Table.B2b or Gstr1Table.B2bReverseCharge or Gstr1Table.Sez).ToList();
        var sheet = Sheet(workbook, "b2b,sez,de", "Summary For B2B, SEZ, DE (4A, 4B, 6B, 6C)",
        [
            "GSTIN/UIN of Recipient", "Receiver Name", "Invoice Number", "Invoice date", "Invoice Value", "Place Of Supply", "Reverse Charge",
            "Applicable % of Tax Rate", "Invoice Type", "E-Commerce GSTIN", "Rate", "Taxable Value", "Cess Amount"
        ]);
        Summary(sheet, (1, "No. of Recipients", docs.Select(d => d.Gstin).Distinct().Count()), (3, "No. of Invoices", docs.Count),
            (5, "Total Invoice Value", Money(docs.Sum(d => d.Value))), (12, "Total Taxable Value", Money(docs.Sum(d => d.Taxable))),
            (13, "Total Cess", 0));
        int row = HeadingRow + 1;
        foreach (Gstr1Document doc in docs)
        {
            foreach (Gstr1Item item in doc.Items)
            {
                Row(sheet, row++, Text(doc.Gstin), doc.CustomerName, doc.Number, Date(doc.Date), Money(doc.Value), Place(doc.PlaceOfSupply),
                    doc.ReverseCharge ? "Y" : "N", Blank.Value, InvoiceType(doc.InvoiceType), Blank.Value, item.Rate, Money(item.Taxable), Money(item.Cess));
            }
        }
    }

    private static void B2cl(XLWorkbook workbook, Gstr1Return ret)
    {
        var docs = ret.Documents.Where(d => d.Table == Gstr1Table.B2cl).ToList();
        var sheet = Sheet(workbook, "b2cl", "Summary For B2CL(5)",
        [
            "Invoice Number", "Invoice date", "Invoice Value", "Place Of Supply", "Applicable % of Tax Rate", "Rate", "Taxable Value",
            "Cess Amount", "E-Commerce GSTIN"
        ]);
        Summary(sheet, (1, "No. of Invoices", docs.Count), (3, "Total Invoice Value", Money(docs.Sum(d => d.Value))),
            (7, "Total Taxable Value", Money(docs.Sum(d => d.Taxable))), (8, "Total Cess", 0));
        int row = HeadingRow + 1;
        foreach (Gstr1Document doc in docs)
        {
            foreach (Gstr1Item item in doc.Items)
            {
                Row(sheet, row++, doc.Number, Date(doc.Date), Money(doc.Value), Place(doc.PlaceOfSupply), Blank.Value, item.Rate,
                    Money(item.Taxable), Money(item.Cess), Blank.Value);
            }
        }
    }

    private static void B2cs(XLWorkbook workbook, Gstr1Return ret)
    {
        var sheet = Sheet(workbook, "b2cs", "Summary For B2CS(7)",
            ["Type", "Place Of Supply", "Applicable % of Tax Rate", "Rate", "Taxable Value", "Cess Amount", "E-Commerce GSTIN"]);
        Summary(sheet, (5, "Total Taxable Value", Money(ret.B2cs.Sum(r => r.Taxable))), (6, "Total Cess", 0));
        int row = HeadingRow + 1;
        foreach (Gstr1B2csRow line in ret.B2cs)
        {
            Row(sheet, row++, "OE", Place(line.Place), Blank.Value, line.Rate, Money(line.Taxable), 0, Blank.Value);
        }
    }

    private static void Cdnr(XLWorkbook workbook, Gstr1Return ret)
    {
        var notes = ret.Documents.Where(d => d.Table == Gstr1Table.NotesRegistered).ToList();
        var sheet = Sheet(workbook, "cdnr", "Summary For CDNR(9B)",
        [
            "GSTIN/UIN of Recipient", "Receiver Name", "Note Number", "Note Date", "Note Type", "Place Of Supply", "Reverse Charge",
            "Note Supply Type", "Note Value", "Applicable % of Tax Rate", "Rate", "Taxable Value", "Cess Amount"
        ]);
        Summary(sheet, (1, "No. of Recipients", notes.Select(d => d.Gstin).Distinct().Count()), (3, "No. of Notes", notes.Count),
            (9, "Total Note Value", Money(notes.Sum(d => Math.Abs(d.Value)))), (12, "Total Taxable Value", Money(notes.Sum(d => Math.Abs(d.Taxable)))),
            (13, "Total Cess", 0));
        int row = HeadingRow + 1;
        foreach (Gstr1Document note in notes)
        {
            foreach (Gstr1Item item in note.Items)
            {
                Row(sheet, row++, Text(note.Gstin), note.CustomerName, note.Number, Date(note.Date), note.Source == Gstr1Source.CreditNote ? "C" : "D",
                    Place(note.PlaceOfSupply), note.ReverseCharge ? "Y" : "N", InvoiceType(note.InvoiceType), Money(Math.Abs(note.Value)), Blank.Value,
                    item.Rate, Money(Math.Abs(item.Taxable)), Money(Math.Abs(item.Cess)));
            }
        }
    }

    private static void Cdnur(XLWorkbook workbook, Gstr1Return ret)
    {
        var notes = ret.Documents.Where(d => d.Table == Gstr1Table.NotesUnregistered).ToList();
        var sheet = Sheet(workbook, "cdnur", "Summary For CDNUR(9B)",
        [
            "UR Type", "Note Number", "Note Date", "Note Type", "Place Of Supply", "Note Value", "Applicable % of Tax Rate", "Rate",
            "Taxable Value", "Cess Amount"
        ]);
        Summary(sheet, (2, "No. of Notes", notes.Count), (6, "Total Note Value", Money(notes.Sum(d => Math.Abs(d.Value)))),
            (9, "Total Taxable Value", Money(notes.Sum(d => Math.Abs(d.Taxable)))), (10, "Total Cess", 0));
        int row = HeadingRow + 1;
        foreach (Gstr1Document note in notes)
        {
            string type = Gstr1File.UnregisteredNoteType(note);
            foreach (Gstr1Item item in note.Items)
            {
                Row(sheet, row++, type, note.Number, Date(note.Date), note.Source == Gstr1Source.CreditNote ? "C" : "D",
                    Text(type == "B2CL" ? Place(note.PlaceOfSupply) : null), Money(Math.Abs(note.Value)), Blank.Value, item.Rate,
                    Money(Math.Abs(item.Taxable)), Money(Math.Abs(item.Cess)));
            }
        }
    }

    private static void Exports(XLWorkbook workbook, Gstr1Return ret)
    {
        var docs = ret.Documents.Where(d => d.Table == Gstr1Table.Exports).ToList();
        var sheet = Sheet(workbook, "exp", "Summary For EXP(6)",
        [
            "Export Type", "Invoice Number", "Invoice date", "Invoice Value", "Port Code", "Shipping Bill Number", "Shipping Bill Date", "Rate",
            "Taxable Value", "Cess Amount"
        ]);
        Summary(sheet, (2, "No. of Invoices", docs.Count), (4, "Total Invoice Value", Money(docs.Sum(d => d.Value))),
            (9, "Total Taxable Value", Money(docs.Sum(d => d.Taxable))), (10, "Total Cess", 0));
        int row = HeadingRow + 1;
        foreach (Gstr1Document doc in docs)
        {
            foreach (Gstr1Item item in doc.Items)
            {
                Row(sheet, row++, doc.ExportType ?? "WOPAY", doc.Number, Date(doc.Date), Money(doc.Value), Text(doc.PortCode),
                    Text(doc.ShippingBillNumber), Text(doc.ShippingBillDate is { } shipped ? Date(shipped) : null), item.Rate,
                    Money(item.Taxable), Money(item.Cess));
            }
        }
    }

    private static void Exempt(XLWorkbook workbook, Gstr1Return ret)
    {
        var sheet = Sheet(workbook, "exemp", "Summary For Nil rated, exempted and non GST outward supplies (8)",
            ["Description", "Nil Rated Supplies", "Exempted(other than nil rated/non GST supply)", "Non-GST Supplies"]);
        Summary(sheet, (2, "Total Nil Rated Supplies", Money(ret.Nil.Sum(r => r.Amounts.Nil))),
            (3, "Total Exempted Supplies", Money(ret.Nil.Sum(r => r.Amounts.Exempt))), (4, "Total Non-GST Supplies", Money(ret.Nil.Sum(r => r.Amounts.NonGst))));
        int row = HeadingRow + 1;
        foreach (var (inter, business, label) in new[]
                 {
                     (true, true, "Inter-State supplies to registered persons"), (false, true, "Intra-State supplies to registered persons"),
                     (true, false, "Inter-State supplies to unregistered persons"), (false, false, "Intra-State supplies to unregistered persons")
                 })
        {
            var amounts = ret.Nil.FirstOrDefault(r => r.InterState == inter && r.ToBusinesses == business)?.Amounts ?? default;
            Row(sheet, row++, label, Money(amounts.Nil), Money(amounts.Exempt), Money(amounts.NonGst));
        }
    }

    private static void Hsn(XLWorkbook workbook, string name, string title, IReadOnlyList<Gstr1HsnRow> rows)
    {
        var sheet = Sheet(workbook, name, title,
        [
            "HSN", "Description", "UQC", "Total Quantity", "Total Value", "Rate", "Taxable Value", "Integrated Tax Amount", "Central Tax Amount",
            "State/UT Tax Amount", "Cess Amount"
        ]);
        Summary(sheet, (1, "No. of HSN", rows.Count), (5, "Total Value", Money(rows.Sum(r => r.Taxable + r.Tax.Total))),
            (7, "Total Taxable Value", Money(rows.Sum(r => r.Taxable))), (8, "Total Integrated Tax", Money(rows.Sum(r => r.Tax.Igst))),
            (9, "Total Central Tax", Money(rows.Sum(r => r.Tax.Cgst))), (10, "Total State/UT Tax", Money(rows.Sum(r => r.Tax.Sgst))), (11, "Total Cess", 0));
        int row = HeadingRow + 1;
        foreach (Gstr1HsnRow line in rows)
        {
            Row(sheet, row++, line.Hsn, line.Description, Unit(line.Unit), line.Quantity, Money(line.Taxable + line.Tax.Total), line.Rate,
                Money(line.Taxable), Money(line.Tax.Igst), Money(line.Tax.Cgst), Money(line.Tax.Sgst), 0);
        }
    }

    /// <summary>A unit as the offline tool's list gives it, such as NOS-NUMBERS; NA for a service.</summary>
    public static string Unit(string code) =>
        code == GstUnits.ForServices ? code : $"{code}-{GstUnits.NameOf(code).ToUpperInvariant()}";

    private static void Documents(XLWorkbook workbook, Gstr1Return ret)
    {
        var sheet = Sheet(workbook, "docs", "Summary of documents issued during the tax period (13)",
            ["Nature of Document", "Sr. No. From", "Sr. No. To", "Total Number", "Cancelled"]);
        Summary(sheet, (4, "Total Number", ret.DocumentsIssued.Sum(r => r.Total)), (5, "Total Cancelled", ret.DocumentsIssued.Sum(r => r.Cancelled)));
        int row = HeadingRow + 1;
        foreach (Gstr1DocumentRange range in ret.DocumentsIssued)
        {
            Row(sheet, row++, NatureName(range.Nature), range.From, range.To, range.Total, range.Cancelled);
        }
    }

    /// <summary>The name table 13 gives a kind of document.</summary>
    public static string NatureName(int nature) => nature switch
    {
        1 => "Invoices for outward supply",
        2 => "Invoices for inward supply from unregistered person",
        4 => "Debit Note",
        5 => "Credit Note",
        7 => "Payment Voucher",
        _ => string.Empty
    };
}
