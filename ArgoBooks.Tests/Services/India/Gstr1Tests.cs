using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ClosedXML.Excel;
using Xunit;
using static ArgoBooks.Tests.Services.India.Gstr1SampleBooks;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Tests.Services.India;

/// <summary>GSTR-1 and the IFF from the books: the tables, totals, HSN summary and documents of section 3's December, and the upload file and workbook.</summary>
public class Gstr1Tests
{
    private static Gstr1Return Build(CompanyData data, DateTime? start = null, DateTime? end = null, bool iff = false, decimal? limit = null) =>
        Gstr1.Build(data, Registration(data), start ?? December, end ?? DecemberEnd, iff, GstReturnListTests.Rules, limit);

    private static void AssertTable(Gstr1Return ret, Gstr1Table table, int documents, decimal taxable, decimal igst, decimal cgst)
    {
        var total = ret.TableOf(table);
        Assert.Equal((documents, taxable, new GstHeads(igst, cgst, cgst)), (total.Documents, total.Taxable, total.Tax));
    }

    [Fact(DisplayName = "S15: December's tables are 4A, 5, 7 and 9B, coming to 64 documents, ₹13,05,000 and ₹2,16,050 of tax")]
    public void December_Tables()
    {
        var ret = December1();

        AssertTable(ret, Gstr1Table.B2b, 9, 4_86_000m, 19_800m, 33_840m);
        AssertTable(ret, Gstr1Table.B2cl, 1, 1_20_000m, 21_600m, 0m);
        AssertTable(ret, Gstr1Table.B2cs, 53, 7_17_000m, 5_760m, 52_225m);
        AssertTable(ret, Gstr1Table.NotesRegistered, 1, -18_000m, 0m, -1_620m);
        Assert.All(new[] { Gstr1Table.B2bReverseCharge, Gstr1Table.Exports, Gstr1Table.Sez, Gstr1Table.NilExempt, Gstr1Table.NotesUnregistered },
            t => Assert.True(ret.TableOf(t).IsEmpty));
        Assert.Equal((64, 13_05_000m, new GstHeads(47_160m, 84_445m, 84_445m)), (ret.Total.Documents, ret.Total.Taxable, ret.Total.Tax));
        Assert.Equal(2_16_050m, ret.TaxOnSales);
        Assert.Empty(ret.Problems);
        Assert.False(ret.IsNil);
    }

    [Fact(DisplayName = "S15: table 7 is Maharashtra at 18% and 5%, Goa and Gujarat at 18%")]
    public void December_B2csRows()
    {
        var rows = December1().B2cs.Select(r => (r.Place.Code, r.Rate, r.Taxable, r.Tax)).ToList();

        Assert.Equal(
        [
            ("27", 18m, 5_40_000m, new GstHeads(0m, 48_600m, 48_600m)),
            ("27", 5m, 1_45_000m, new GstHeads(0m, 3_625m, 3_625m)),
            ("24", 18m, 12_000m, new GstHeads(2_160m, 0m, 0m)),
            ("30", 18m, 20_000m, new GstHeads(3_600m, 0m, 0m)),
        ], rows);
    }

    [Fact(DisplayName = "S15: the Tables tab notes the cancelled invoice and the sale in table 5")]
    public void December_Notes()
    {
        var notes = December1().Notes;

        Assert.Equal(2, notes.Count);
        Assert.Equal(("{0} was cancelled. It's counted under Documents issued only.", "INV/26-27/0420"), (notes[0].English, notes[0].Args[0]));
        Assert.Equal("{0} to {1} is over ₹1 lakh and to another state, so it's in table 5.", notes[1].English);
        Assert.Equal(["INV/26-27/0451", "Ravi Menon"], notes[1].Args);
    }

    [Fact(DisplayName = "S16: the HSN summary's B2B side takes Kothari's credit note off chairs and fitting")]
    public void December_HsnBusinesses()
    {
        var rows = December1().HsnBusinesses.Select(r => (r.Hsn, r.Description, r.Unit, r.Quantity, r.Rate, r.Taxable, r.Tax)).ToList();

        Assert.Equal(
        [
            ("9401", "Seats", "NOS", 40m, 18m, 2_33_200m, new GstHeads(4_860m, 18_558m, 18_558m)),
            ("9403", "Other furniture", "NOS", 5m, 18m, 1_90_000m, new GstHeads(13_680m, 10_260m, 10_260m)),
            ("9405", "Lamps and lighting fittings", "NOS", 7m, 18m, 22_400m, new GstHeads(0m, 2_016m, 2_016m)),
            ("9987", "Maintenance and installation", "NA", 0m, 18m, 22_400m, new GstHeads(1_260m, 1_386m, 1_386m)),
        ], rows);
    }

    [Fact(DisplayName = "S16: the HSN summary's B2C side adds up to tables 5 and 7")]
    public void December_HsnConsumers()
    {
        var ret = December1();
        var rows = ret.HsnConsumers.Select(r => (r.Hsn, r.Unit, r.Quantity, r.Rate, r.Taxable, r.Tax)).ToList();

        Assert.Equal(
        [
            ("6303", "NOS", 100m, 5m, 1_45_000m, new GstHeads(0m, 3_625m, 3_625m)),
            ("9401", "NOS", 47m, 18m, 2_70_400m, new GstHeads(12_672m, 18_000m, 18_000m)),
            ("9403", "NOS", 8m, 18m, 3_04_000m, new GstHeads(13_680m, 20_520m, 20_520m)),
            ("9405", "NOS", 30m, 18m, 96_000m, new GstHeads(0m, 8_640m, 8_640m)),
            ("9987", "NA", 0m, 18m, 21_600m, new GstHeads(1_008m, 1_440m, 1_440m)),
        ], rows);
        Assert.Equal(8_37_000m, ret.HsnConsumers.Sum(r => r.Taxable));
    }

    [Fact(DisplayName = "S16: documents issued in December: 64 invoices with one cancelled, a credit note, two self-invoices and two payment vouchers")]
    public void December_DocumentsIssued()
    {
        var rows = December1().DocumentsIssued.Select(r => (r.Nature, r.From, r.To, r.Total, r.Cancelled, r.Issued)).ToList();

        Assert.Equal(
        [
            (1, "INV/26-27/0398", "INV/26-27/0461", 64, 1, 63),
            (2, "SI/26-27/0010", "SI/26-27/0011", 2, 0, 2),
            (5, "CN/26-27/0009", "CN/26-27/0009", 1, 0, 1),
            (7, "PV/26-27/0010", "PV/26-27/0011", 2, 0, 2),
        ], rows);
    }

    [Fact(DisplayName = "S14: the GST Returns page's figures for GSTR-1 come from the builder, with a line for every document")]
    public void Figures_FromTheBuilder()
    {
        var figures = Gstr1.FiguresOf(December1());

        Assert.Equal((2_16_050m, GstAmountKind.OnSales), (figures.Amount, figures.AmountKind));
        Assert.Equal(64, figures.Lines.Count(l => l.IsDocument));
        var note = figures.Lines.Single(l => l.Key == "doc:CN/26-27/0009");
        Assert.Equal((-3_240m, -18_000m, "9B", "27AAKFK3302L1ZA"), (note.Amount, note.Taxable, note.Facts!.Table, note.Facts.Gstin));
        Assert.Equal(13_05_000m, figures.Lines.Single(l => l.Key == "sales.taxable").Amount);
    }

    [Fact]
    public void FiledFigures_KeepWhatEachDocumentWasReportedAs()
    {
        var data = DecemberBooks();
        var ret = December1(data);
        var rule = new ReturnRule { Id = Gstr1.ReturnId, Name = "GSTR-1" };
        var scheduled = new ScheduledReturn(rule, December, DecemberEnd, new DateTime(2027, 1, 11), new DateTime(2027, 1, 11));

        var (filed, _) = GstFilings.Record(data, Registration(data), scheduled, Gstr1.FiguresOf(ret), new GstFilingDetails(new DateTime(2027, 1, 10), "AA2712260012345"), rules: GstReturnListTests.Rules);

        var line = filed.Lines.Single(l => l.Key == "doc:INV/26-27/0416");
        Assert.Equal(("4A", "30AACCG4410H1ZB", "30"), (line.Facts!.Table, line.Facts.Gstin, line.Facts.PlaceOfSupply));
        Assert.Equal([("9403", 76_000m, 13_680m), ("9987", 4_000m, 720m)], line.Facts.Lines.Select(l => (l.Hsn, l.Taxable, l.Igst)));
    }

    [Fact(DisplayName = "The upload file lists 4A by GSTIN, table 5 by state, table 7's totals, the credit note, the HSN summary and documents issued")]
    public void UploadFile_Sections()
    {
        using var file = JsonDocument.Parse(Gstr1File.Build(December1()));
        var root = file.RootElement;

        Assert.Equal(("27AKXPD4821M1ZM", "122026"), (root.GetProperty("gstin").GetString(), root.GetProperty("fp").GetString()));
        var kothari = root.GetProperty("b2b").EnumerateArray().Single(b => b.GetProperty("ctin").GetString() == "27AAKFK3302L1ZA");
        var first = kothari.GetProperty("inv")[0];
        Assert.Equal(("INV/26-27/0399", "01-12-2026", 80_240m, "27", "N", "R"),
            (first.GetProperty("inum").GetString(), first.GetProperty("idt").GetString(), first.GetProperty("val").GetDecimal(),
                first.GetProperty("pos").GetString(), first.GetProperty("rchrg").GetString(), first.GetProperty("inv_typ").GetString()));
        var item = first.GetProperty("itms")[0];
        var detail = item.GetProperty("itm_det");
        Assert.Equal((1, 18m, 68_000m, 6_120m, 6_120m), (item.GetProperty("num").GetInt32(), detail.GetProperty("rt").GetDecimal(),
            detail.GetProperty("txval").GetDecimal(), detail.GetProperty("camt").GetDecimal(), detail.GetProperty("samt").GetDecimal()));
        Assert.False(detail.TryGetProperty("iamt", out _));

        var b2cl = Assert.Single(root.GetProperty("b2cl").EnumerateArray());
        Assert.Equal(("29", 1_41_600m, 21_600m), (b2cl.GetProperty("pos").GetString(), b2cl.GetProperty("inv")[0].GetProperty("val").GetDecimal(),
            b2cl.GetProperty("inv")[0].GetProperty("itms")[0].GetProperty("itm_det").GetProperty("iamt").GetDecimal()));

        Assert.Equal(4, root.GetProperty("b2cs").GetArrayLength());
        var goa = root.GetProperty("b2cs").EnumerateArray().Single(r => r.GetProperty("pos").GetString() == "30");
        Assert.Equal(("INTER", "OE", 20_000m, 3_600m), (goa.GetProperty("sply_ty").GetString(), goa.GetProperty("typ").GetString(),
            goa.GetProperty("txval").GetDecimal(), goa.GetProperty("iamt").GetDecimal()));

        var note = root.GetProperty("cdnr")[0].GetProperty("nt")[0];
        Assert.Equal(("C", "CN/26-27/0009", "18-12-2026", 21_240m, 18_000m, 1_620m), (note.GetProperty("ntty").GetString(), note.GetProperty("nt_num").GetString(),
            note.GetProperty("nt_dt").GetString(), note.GetProperty("val").GetDecimal(),
            note.GetProperty("itms")[0].GetProperty("itm_det").GetProperty("txval").GetDecimal(),
            note.GetProperty("itms")[0].GetProperty("itm_det").GetProperty("camt").GetDecimal()));

        var hsn = root.GetProperty("hsn");
        Assert.Equal((4, 5), (hsn.GetProperty("hsn_b2b").GetArrayLength(), hsn.GetProperty("hsn_b2c").GetArrayLength()));
        var fitting = hsn.GetProperty("hsn_b2b")[3];
        Assert.Equal(("9987", "NA", 0m, 22_400m), (fitting.GetProperty("hsn_sc").GetString(), fitting.GetProperty("uqc").GetString(),
            fitting.GetProperty("qty").GetDecimal(), fitting.GetProperty("txval").GetDecimal()));

        var documents = root.GetProperty("doc_issue").GetProperty("doc_det");
        Assert.Equal([1, 2, 5, 7], documents.EnumerateArray().Select(d => d.GetProperty("doc_num").GetInt32()));
        var invoices = documents[0].GetProperty("docs")[0];
        Assert.Equal(("INV/26-27/0398", "INV/26-27/0461", 64, 1, 63), (invoices.GetProperty("from").GetString(), invoices.GetProperty("to").GetString(),
            invoices.GetProperty("totnum").GetInt32(), invoices.GetProperty("cancel").GetInt32(), invoices.GetProperty("net_issue").GetInt32()));
        Assert.Equal("GSTR1_27AKXPD4821M1ZM_122026.json", Gstr1File.FileName(December1()));
    }

    [Fact(DisplayName = "A file over the portal's limit is split into numbered files, with the summaries in the first")]
    public void UploadFile_SplitsWhenTooBig()
    {
        var ret = December1();
        int whole = System.Text.Encoding.UTF8.GetByteCount(Gstr1File.Build(ret));

        var parts = Gstr1File.Parts(ret, whole * 2 / 3);

        Assert.True(parts.Count >= 2);
        Assert.Equal("GSTR1_27AKXPD4821M1ZM_122026_1.json", parts[0].FileName);
        Assert.All(parts, p => Assert.True(System.Text.Encoding.UTF8.GetByteCount(p.Json) <= whole * 2 / 3));
        using var first = JsonDocument.Parse(parts[0].Json);
        using var last = JsonDocument.Parse(parts[^1].Json);
        Assert.True(first.RootElement.TryGetProperty("hsn", out _));
        Assert.False(last.RootElement.TryGetProperty("hsn", out _));
        Assert.Single(Gstr1File.Parts(ret));
    }

    [Fact(DisplayName = "The workbook has the offline tool's sheets, headings in row 4 and one row for each rate of each document")]
    public void Workbook_SheetsAndRows()
    {
        using var workbook = Gstr1Workbook.Build(December1());

        Assert.Equal(["b2b,sez,de", "b2cl", "b2cs", "cdnr", "cdnur", "exp", "exemp", "hsn(b2b)", "hsn(b2c)", "docs"], workbook.Worksheets.Select(s => s.Name));
        var b2b = workbook.Worksheet("b2b,sez,de");
        Assert.Equal("GSTIN/UIN of Recipient", b2b.Cell(4, 1).GetString());
        Assert.Equal("Cess Amount", b2b.Cell(4, 13).GetString());
        Assert.Equal(("27AAKFK3302L1ZA", "INV/26-27/0399", "01-Dec-2026", "27-Maharashtra", "Regular B2B", 18m, 68_000m),
            (b2b.Cell(5, 1).GetString(), b2b.Cell(5, 3).GetString(), b2b.Cell(5, 4).GetString(), b2b.Cell(5, 6).GetString(), b2b.Cell(5, 9).GetString(),
                (decimal)b2b.Cell(5, 11).GetDouble(), (decimal)b2b.Cell(5, 12).GetDouble()));
        Assert.Equal(9, b2b.RowsUsed().Count() - Gstr1Workbook.HeadingRow);
        var hsn = workbook.Worksheet("hsn(b2c)");
        Assert.Equal(("6303", "NOS-NUMBERS", 1_52_250m), (hsn.Cell(5, 1).GetString(), hsn.Cell(5, 3).GetString(), (decimal)hsn.Cell(5, 5).GetDouble()));
        var docs = workbook.Worksheet("docs");
        Assert.Equal(("Invoices for outward supply", "INV/26-27/0398", 64, 1), (docs.Cell(5, 1).GetString(), docs.Cell(5, 2).GetString(),
            (int)docs.Cell(5, 4).GetDouble(), (int)docs.Cell(5, 5).GetDouble()));
    }

    [Fact(DisplayName = "Table 5 starts above ₹1 lakh from 1 August 2024 and above ₹2.5 lakh before")]
    public void B2clLimit_ByDate()
    {
        var data = IndiaSampleBooks.Books();
        Sale(data, 1, 3, Ravi, Line(data, Chair, 1, 84_745.76m, "IN:igst-18"));
        Sale(data, 2, 4, Ravi, Line(data, Chair, 1, 84_746m, "IN:igst-18"));

        var ret = Build(data);

        Assert.Equal(Gstr1Table.B2cs, ret.Documents.Single(d => d.Number == "INV/26-27/0001").Table);
        Assert.Equal(Gstr1Table.B2cl, ret.Documents.Single(d => d.Number == "INV/26-27/0002").Table);
        Assert.Equal((1_00_000m, 2_50_000m), (Gstr1.B2clLimit(new DateTime(2024, 8, 1)), Gstr1.B2clLimit(new DateTime(2024, 7, 31))));
    }

    [Fact(DisplayName = "An export under a letter of undertaking goes in 6A without IGST, and its credit note in 9B for consumers")]
    public void Export_AndItsCreditNote()
    {
        var data = IndiaSampleBooks.Books();
        var invoice = Sale(data, 1, 3, Harbourline, Line(data, Table, 2, code: "IN:export"));
        invoice.Total = 76_000m;
        invoice.India = new InvoiceIndia { PortCode = "INNSA1", ShippingBillNumber = "4567890", ShippingBillDate = new DateTime(2026, 12, 6) };
        data.CorrectionNotes = [Note(invoice, 10, 38_000m, "IN:export", "9403", 1)];

        var ret = Build(data);

        var export = ret.Documents.Single(d => d.Id == invoice.Id);
        Assert.Equal((Gstr1Table.Exports, "WOPAY", "96", 76_000m), (export.Table, export.ExportType, export.PlaceOfSupply.Code, export.Taxable));
        Assert.Equal(new Gstr1Item(18m, 76_000m, default), Assert.Single(export.Items));
        var note = ret.Documents.Single(d => d.IsNote);
        Assert.Equal((Gstr1Table.NotesUnregistered, -38_000m), (note.Table, note.Taxable));
        using var file = JsonDocument.Parse(Gstr1File.Build(ret));
        var exp = file.RootElement.GetProperty("exp")[0];
        Assert.Equal(("WOPAY", "INNSA1", "4567890", "06-12-2026"), (exp.GetProperty("exp_typ").GetString(), exp.GetProperty("inv")[0].GetProperty("sbpcode").GetString(),
            exp.GetProperty("inv")[0].GetProperty("sbnum").GetString(), exp.GetProperty("inv")[0].GetProperty("sbdt").GetString()));
        var cdnur = file.RootElement.GetProperty("cdnur")[0];
        Assert.Equal("EXPWOP", cdnur.GetProperty("typ").GetString());
        Assert.False(cdnur.TryGetProperty("pos", out _));
    }

    [Fact(DisplayName = "A sale to an SEZ unit goes in 6B, a reverse-charge sale in 4B with its tax left out of the tax on sales")]
    public void Sez_AndReverseCharge()
    {
        var data = IndiaSampleBooks.Books();
        data.GetCustomer(Goa)!.India = new CustomerIndia { GstStatus = GstStatus.Sez };
        Sale(data, 1, 3, Goa, Line(data, Table, 1, code: "IN:export"));
        Sale(data, 2, 4, Cafe, Line(data, Fitting, 1, 10_000m, "IN:reverse-charge-sale"));

        var ret = Build(data);

        var sez = ret.Documents.Single(d => d.Number == "INV/26-27/0001");
        Assert.Equal((Gstr1Table.Sez, "SEWOP"), (sez.Table, sez.InvoiceType));
        var reverse = ret.Documents.Single(d => d.Number == "INV/26-27/0002");
        Assert.Equal((Gstr1Table.B2bReverseCharge, true, new GstHeads(0m, 900m, 900m)), (reverse.Table, reverse.ReverseCharge, reverse.Tax));
        Assert.Equal(0m, ret.TaxOnSales);
        Assert.Contains(ret.Notes, n => n.English.Contains("reverse charge", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Table 8 adds up nil-rated, exempt and non-GST sales by inter-state or not and business or consumer")]
    public void NilExempt_Rows()
    {
        var data = IndiaSampleBooks.Books();
        Sale(data, 1, 3, Cafe, Line(data, Lamp, 1, 5_000m, "IN:exempt"), Line(data, Lamp, 1, 2_000m, "IN:nil-rated"));
        Sale(data, 2, 4, Ravi, Line(data, Lamp, 1, 3_000m, "IN:none"));
        Sale(data, 3, 5, Cafe, Line(data, Lamp, 1), Line(data, Lamp, 1, 1_000m, "IN:exempt"));

        var ret = Build(data);

        Assert.Equal(
        [
            ("INTRB2C", new Gstr1Untaxed(0m, 0m, 3_000m)),
            ("INTRAB2B", new Gstr1Untaxed(2_000m, 6_000m, 0m)),
        ], ret.Nil.Select(r => (r.SupplyType, r.Amounts)));
        Assert.Equal((3, 11_000m), (ret.TableOf(Gstr1Table.NilExempt).Documents, ret.TableOf(Gstr1Table.NilExempt).Taxable));
        Assert.Equal(Gstr1Table.B2b, ret.Documents.Single(d => d.Number == "INV/26-27/0003").Table);
        Assert.Contains(ret.HsnBusinesses, r => r.Hsn == "9405" && r.Rate == 0m && r.Taxable == 8_000m);
    }

    [Fact(DisplayName = "A credit note on a counter sale comes off table 7 for its state and rate")]
    public void CreditNoteOnACounterSale_NetsTable7()
    {
        var data = IndiaSampleBooks.Books();
        var invoice = Sale(data, 1, 3, Ravi, Line(data, Chair, 2, code: "IN:igst-18"));
        data.CorrectionNotes = [Note(invoice, 1, 6_400m, "IN:igst-18", "9401", 1)];

        var ret = Build(data);

        var row = Assert.Single(ret.B2cs);
        Assert.Equal(("29", 6_400m, new GstHeads(1_152m, 0m, 0m)), (row.Place.Code, row.Taxable, row.Tax));
        Assert.Equal(1m, Assert.Single(ret.HsnConsumers).Quantity);
    }

    [Fact(DisplayName = "Fix these before filing: a registered customer without a GSTIN, a missing HSN code, a long number, a number used twice and IGST with no state")]
    public void Problems()
    {
        var data = IndiaSampleBooks.Books();
        data.Customers.Add(new Customer { Id = "CUS-REG", Name = "Shah Traders", India = new CustomerIndia { GstStatus = GstStatus.Registered } });
        Sale(data, 1, 3, "CUS-REG", Line(data, Lamp, 1));
        var missing = Sale(data, 2, 4, Cafe, Line(data, Lamp, 1));
        missing.LineItems[0].HsnCode = "";
        data.GetProduct(Lamp)!.India!.HsnCode = null;
        var longNumber = Sale(data, 3, 5, Cafe, Line(data, Chair, 1));
        longNumber.InvoiceNumber = "INVOICE/2026-27/0003";
        Sale(data, 4, 6, Cafe, Line(data, Chair, 1));
        Sale(data, 4, 7, Cafe, Line(data, Chair, 1)).Id = "INV-DUPLICATE";
        data.Customers.Add(new Customer { Id = "CUS-NOWHERE", Name = "Counter" });
        Sale(data, 5, 8, "CUS-NOWHERE", Line(data, Chair, 1, code: "IN:igst-18"));

        var kinds = Build(data).Problems.Select(p => p.Kind).ToList();

        Assert.Contains(Gstr1ProblemKind.RegisteredWithoutGstin, kinds);
        Assert.Contains(Gstr1ProblemKind.MissingHsn, kinds);
        Assert.Contains(Gstr1ProblemKind.NumberTooLong, kinds);
        Assert.Contains(Gstr1ProblemKind.NumberUsedTwice, kinds);
        Assert.Contains(Gstr1ProblemKind.NoPlaceOfSupply, kinds);
    }

    [Fact(DisplayName = "A draft holding a number counts as cancelled under Documents issued, and every number a series skipped goes with the document before it")]
    public void DocumentsIssued_DraftsAndGaps()
    {
        var data = IndiaSampleBooks.Books();
        Sale(data, 1, 3, Cafe, Line(data, Chair, 1));
        Sale(data, 2, 4, Cafe, Line(data, Chair, 1)).Status = InvoiceStatus.Draft;
        Sale(data, 4, 5, Cafe, Line(data, Chair, 1));
        var january = Sale(data, 5, 5, Cafe, Line(data, Chair, 1));
        january.IssueDate = new DateTime(2027, 1, 5);
        new DocumentNumbering(data).SetNextNumber(DocumentKind.TaxInvoice, new DateTime(2027, 1, 5), 7);

        var december = Build(data);
        var janReturn = Build(data, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31));

        Assert.Equal(("INV/26-27/0001", "INV/26-27/0004", 4, 2), (december.DocumentsIssued[0].From, december.DocumentsIssued[0].To,
            december.DocumentsIssued[0].Total, december.DocumentsIssued[0].Cancelled));
        Assert.Contains(december.Notes, n => n.English.StartsWith("{0} is still a draft", StringComparison.Ordinal));
        Assert.Equal(("INV/26-27/0005", "INV/26-27/0006", 2, 1), (janReturn.DocumentsIssued[0].From, janReturn.DocumentsIssued[0].To,
            janReturn.DocumentsIssued[0].Total, janReturn.DocumentsIssued[0].Cancelled));
    }

    [Fact(DisplayName = "The IFF has only sales to businesses and their notes, and says when they come to more than its ₹50 lakh")]
    public void Iff_BusinessesOnly()
    {
        var data = DecemberBooks();

        var iff = Build(data, iff: true, limit: 4_00_000m);

        Assert.Equal(10, iff.Documents.Count);
        Assert.All(iff.Documents, d => Assert.Contains(d.Table, Gstr1.IffTables));
        Assert.Empty(iff.HsnBusinesses);
        Assert.Empty(iff.DocumentsIssued);
        Assert.Equal(Gstr1ProblemKind.OverIffLimit, Assert.Single(iff.Problems).Kind);
        Assert.Empty(Build(data, iff: true, limit: 50_00_000m).Problems);
        Assert.Equal("IFF_27AKXPD4821M1ZM_122026.json", Gstr1File.FileName(iff));
    }

    [Fact(DisplayName = "A quarter's GSTR-1 leaves out what the IFF already filed, and still counts its tax")]
    public void Quarter_LeavesOutTheIff()
    {
        var data = DecemberBooks();
        var reg = Registration(data);
        var iff = Build(data, iff: true);
        var rule = new ReturnRule { Id = Gstr1.IffId, Name = "IFF" };
        var (filed, _) = GstFilings.Record(data, reg, new ScheduledReturn(rule, December, DecemberEnd, new DateTime(2027, 1, 13), new DateTime(2027, 1, 13)), Gstr1.FiguresOf(iff),
            new GstFilingDetails(new DateTime(2027, 1, 12), "AA2712260099999"), rules: GstReturnListTests.Rules);
        GstFilings.Add(data, filed, null);

        var quarter = Build(data, new DateTime(2026, 10, 1), DecemberEnd);

        Assert.Equal(10, quarter.InIff.Count);
        Assert.True(quarter.TableOf(Gstr1Table.B2b).IsEmpty);
        Assert.Equal(2_16_050m, quarter.TaxOnSales);
        Assert.Contains(quarter.Notes, n => n.English.Contains("IFF", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "A quarter whose sales all went in the IFF still reports their exempt sales and HSN, and is not a nil return")]
    public void Quarter_ReportsWhatTheIffLeavesOut()
    {
        var data = IndiaSampleBooks.Books();
        Registration(data).Frequency = SalesTaxFrequency.Quarterly;
        var sale = Sale(data, 1, 3, Cafe, Line(data, Chair, 1), Line(data, Lamp, 1, 2_000m, "IN:exempt"));
        sale.IssueDate = new DateTime(2026, 10, 3);
        DateTime october = new(2026, 10, 1), octoberEnd = new(2026, 10, 31), due = new(2026, 11, 13);
        var iff = Build(data, october, octoberEnd, iff: true);
        var rule = new ReturnRule { Id = Gstr1.IffId, Name = "IFF" };
        var (filed, _) = GstFilings.Record(data, Registration(data), new ScheduledReturn(rule, october, octoberEnd, due, due), Gstr1.FiguresOf(iff),
            new GstFilingDetails(new DateTime(2026, 11, 12), "AA2711260099999"), rules: GstReturnListTests.Rules);
        GstFilings.Add(data, filed, null);

        var quarter = Build(data, october, DecemberEnd);

        Assert.Single(quarter.InIff);
        Assert.False(quarter.IsNil);
        Assert.False(Gstr1.FiguresOf(quarter).IsNil);
        AssertTable(quarter, Gstr1Table.NilExempt, 1, 2_000m, 0m, 0m);
        Assert.Equal(2_000m, quarter.Nil.Sum(r => r.Amounts.Exempt));
        Assert.Equal([("9401", 6_400m), ("9405", 2_000m)], quarter.HsnBusinesses.Select(r => (r.Hsn, r.Taxable)).OrderBy(r => r.Hsn).ToList());
        Assert.Equal(2_000m, Gstr1.FiguresOf(quarter).Lines.Single(l => l.Key == "sales.untaxed").Amount);
    }

    [Fact]
    public void CreditNoteWithoutGst_IsLeftOutWithANote()
    {
        var data = IndiaSampleBooks.Books();
        var invoice = Sale(data, 1, 3, Cafe, Line(data, Chair, 1));
        var note = Note(invoice, 1, 6_400m, "IN:cgst-sgst-18", "9401", 1);
        note.WithoutGst = true;
        data.CorrectionNotes = [note];

        var ret = Build(data);

        Assert.DoesNotContain(ret.Documents, d => d.IsNote);
        Assert.Contains(ret.Notes, n => n.English.StartsWith("{0} changes only what the customer owes", StringComparison.Ordinal));
    }

    [Fact]
    public void CompositionDealer_HasNothingToReport()
    {
        var data = IndiaSampleBooks.Books(filingMethod: IndiaCompany.CompositionMethodId);
        Sale(data, 1, 3, Cafe, Line(data, Chair, 1));

        Assert.True(Build(data).IsNil);
    }

    private static CorrectionNote Note(Invoice invoice, int number, decimal taxable, string code, string hsn, decimal quantity) => new()
    {
        Id = $"CN/26-27/{number:D4}", Number = $"CN/26-27/{number:D4}", Kind = DocumentKind.CreditNote, Date = new DateTime(2026, 12, 20),
        InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Status = CorrectionNoteStatus.Issued,
        Series = new SeriesNumber { Kind = DocumentKind.CreditNote, Year = 2026, Number = number },
        Lines = [new CorrectionNoteLine { LineIndex = 0, Hsn = hsn, GstUnit = "NOS", GstRate = 18m, TaxCodeId = code, Quantity = quantity, Taxable = taxable }],
        Taxable = taxable, Total = taxable * (1m + (IndiaInvoices.RateInCode(code) ?? 0m) / 100m)
    };
}
