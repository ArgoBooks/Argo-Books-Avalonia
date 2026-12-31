using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;

namespace ArgoBooks.Tests.Services.India;

/// <summary>S9: credit and debit notes, checked against CN/26-27/0009 to Kothari Developers and DN/26-27/0001 to Goa Coastal Resorts in design section 3.</summary>
public class GstNotesTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("IN");
    private const string Kothari = "CUS-KOTHARI";
    private static readonly DateTime NoteDate = new(2026, 12, 22);

    private static CompanyData Books()
    {
        var data = IndiaSampleBooks.Books();
        data.Customers.Add(new Customer
        {
            Id = Kothari, Name = "Kothari Developers LLP", TaxNumber = "27AAKFK3302L1ZA",
            Address = new Address { Street = "Survey 112, Baner Road", City = "Pune", State = "MH", ZipCode = "411045", Country = "India" }
        });
        var numbering = new DocumentNumbering(data);
        numbering.SetNextNumber(DocumentKind.CreditNote, NoteDate, 9);
        return data;
    }

    private static Invoice Sent(CompanyData data, string number, string customerId, DateTime date, string code, params LineItem[] lines)
    {
        foreach (var line in lines)
            line.TaxCodeId = code;
        var taxable = lines.Sum(l => l.Subtotal);
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(code, date)!, taxable, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        var invoice = Invoice(number, customerId, taxable + tax, lines);
        invoice.IssueDate = date;
        invoice.TaxAmount = tax;
        invoice.TaxParts = parts;
        invoice.Status = InvoiceStatus.Sent;
        invoice.Series = new SeriesNumber { Kind = DocumentKind.TaxInvoice, Year = 2026, Number = int.Parse(number[^4..]) };
        invoice.India = new InvoiceIndia { Kind = DocumentKind.TaxInvoice };
        data.Invoices.Add(invoice);
        InvoiceSendService.BookRevenue(invoice, data);
        return invoice;
    }

    /// <summary>INV/26-27/0412 to Kothari Developers, 8 December 2026: 20 office chairs at ₹6,400 and installation at ₹10,000, ₹1,62,840.</summary>
    private static Invoice KothariInvoice(CompanyData data) =>
        Sent(data, "INV/26-27/0412", Kothari, new DateTime(2026, 12, 8), "IN:cgst-sgst-18", Line(data, Chair, 20), Line(data, Fitting, 1, 10_000m));

    /// <summary>INV/26-27/0445 to Goa Coastal Resorts, 23 December 2026: 2 dining tables and 6 bar stools, ₹1,21,540 with IGST.</summary>
    internal static Invoice GoaInvoice(CompanyData data) =>
        Sent(data, "INV/26-27/0445", Goa, new DateTime(2026, 12, 23), "IN:igst-18", Line(data, Table, 2), Line(data, Stool, 6));

    /// <summary>CN/26-27/0009: 2 chairs back and installation cut by ₹5,200.</summary>
    private static CorrectionNote KothariNote(CompanyData data, Invoice invoice, DateTime? date = null)
    {
        var note = CorrectionNotes.Start(data, invoice, DocumentKind.CreditNote, date ?? NoteDate);
        note.Lines[0].Quantity = 2;
        note.Lines[0].Taxable = 12_800m;
        note.Lines[1].Taxable = 5_200m;
        CorrectionNotes.Figure(data, invoice, note, roundToRupees: true, Rules);
        return note;
    }

    [Fact]
    public void TheKothariCreditNote_HasSection3sFigures()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        Assert.Equal(1_62_840m, invoice.Total);

        var note = KothariNote(data, invoice);

        Assert.Equal(18_000m, note.Taxable);
        Assert.Equal([("CGST", 1_620m), ("SGST/UTGST", 1_620m)], note.TaxParts.Select(p => (p.Name, p.Amount)).OrderBy(p => p.Name));
        Assert.Equal(21_240m, note.Total);
        Assert.Equal("CN/26-27/0009", CorrectionNotes.PeekNumber(data, DocumentKind.CreditNote, NoteDate));
    }

    [Fact(DisplayName = "Prices with GST in them: a full credit note for a ₹1,450 curtain panel gives back the ₹1,380.96 taxable value and ₹69.04 of GST the invoice charged, ₹1,450 in all")]
    public void InclusivePrices_AFullCreditNoteAddsUpToTheInvoice()
    {
        var data = Books();
        var date = new DateTime(2026, 12, 10);
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve("IN:cgst-sgst-5", date)!, 1_450m, amountIncludesTax: true);
        var invoice = Invoice("INV/26-27/0430", Cafe, 1_450m, Line(data, Curtain, 1, code: "IN:cgst-sgst-5"));
        invoice.IssueDate = date;
        invoice.PricesIncludeTax = true;
        invoice.TaxParts = parts;
        invoice.TaxAmount = TaxPartMath.Tax(parts);
        invoice.Status = InvoiceStatus.Sent;
        invoice.Series = new SeriesNumber { Kind = DocumentKind.TaxInvoice, Year = 2026, Number = 430 };
        invoice.India = new InvoiceIndia { Kind = DocumentKind.TaxInvoice };
        data.Invoices.Add(invoice);
        Assert.Equal(new[] { 34.52m, 34.52m }, parts.Select(p => p.Amount));

        var source = Assert.Single(CorrectionNotes.Lines(data, invoice));
        Assert.Equal(1_380.96m, source.Taxable);
        var note = CorrectionNotes.Start(data, invoice, DocumentKind.CreditNote, NoteDate);
        note.Lines[0].Quantity = 1;
        note.Lines[0].Taxable = source.TaxableLeft;
        CorrectionNotes.Figure(data, invoice, note, roundToRupees: false, Rules);

        Assert.Equal(69.04m, note.Tax);
        Assert.Equal(1_450m, note.Total);
    }

    [Theory(DisplayName = "Prices with GST in them, on a sale that charges none: a dining table exported under LUT or sold under reverse charge keeps its whole ₹38,000 as its value on a credit note")]
    [InlineData("IN:export", Harbourline)]
    [InlineData("IN:reverse-charge-sale", Cafe)]
    public void InclusivePrices_NoGstCharged_KeepTheWholePrice(string code, string customer)
    {
        var data = Books();
        var invoice = Invoice("INV/26-27/0431", customer, 38_000m, Line(data, Table, 1, code: code));
        invoice.IssueDate = new DateTime(2026, 12, 10);
        invoice.PricesIncludeTax = true;
        invoice.Status = InvoiceStatus.Sent;
        invoice.Series = new SeriesNumber { Kind = DocumentKind.TaxInvoice, Year = 2026, Number = 431 };
        invoice.India = new InvoiceIndia { Kind = DocumentKind.TaxInvoice, ReverseCharge = code == "IN:reverse-charge-sale" };
        data.Invoices.Add(invoice);

        var source = Assert.Single(CorrectionNotes.Lines(data, invoice));

        Assert.Equal(38_000m, source.Taxable);
        Assert.Equal(18m, source.GstRate);
    }

    [Fact]
    public void IssuingTheCreditNote_TakesItOffWhatKothariOwes()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        var note = KothariNote(data, invoice);
        Assert.Equal(new CorrectionNoteEffect(1_62_840m, 1_41_600m, 0m), CorrectionNotes.Effect(data, invoice, note));

        CorrectionNotes.Issue(data, invoice, note);

        Assert.Equal(("CN/26-27/0009", CorrectionNoteStatus.Issued), (note.Number, note.Status));
        Assert.Equal(1_41_600m, invoice.Balance);
        var credit = Assert.Single(data.Payments);
        Assert.Equal((-21_240m, 3_240m, true), (credit.Amount, credit.RefundTaxAmount!.Value, credit.IsCreditNote));
        Assert.Equal(note.CreditPaymentId, credit.Id);
        Assert.Equal("CN/26-27/0010", CorrectionNotes.PeekNumber(data, DocumentKind.CreditNote, NoteDate));
    }

    [Fact]
    public void ALaterNote_CanCreditOnlyWhatIsLeft()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        Assert.Equal((20m, 6_400m), (CorrectionNotes.Lines(data, invoice)[0].QuantityLeft, CorrectionNotes.Lines(data, invoice)[0].UnitTaxable));

        CorrectionNotes.Issue(data, invoice, KothariNote(data, invoice));

        var lines = CorrectionNotes.Lines(data, invoice);
        Assert.Equal((18m, 1_15_200m), (lines[0].QuantityLeft, lines[0].TaxableLeft));
        Assert.Equal((1m, 4_800m), (lines[1].QuantityLeft, lines[1].TaxableLeft));
    }

    [Fact]
    public void TheNoteEditor_PrintsTwoOfTwenty()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        var note = KothariNote(data, invoice);
        CorrectionNotes.Number(data, note);

        var (document, india) = CorrectionNotes.Document(data, note, editing: true, Rules)!.Value;
        var html = System.Net.WebUtility.HtmlDecode(new InvoiceHtmlRenderer(Rules, DefaultTranslationProvider.Instance, (_, _, _) => null)
            .RenderInvoice(document, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "₹", editable: true, india: india));

        Assert.Contains("CREDIT NOTE", html);
        Assert.Contains("CN/26-27/0009", html);
        Assert.Contains("INV/26-27/0412", html);
        Assert.Contains("Qty to credit", html);
        Assert.Contains(">2</span> of 20", html);
        Assert.Contains("12,800.00", html);
        Assert.Contains("5,200.00", html);
        Assert.Contains("18,000.00", html);
        Assert.Contains("21,240.00", html);
        Assert.DoesNotContain("data-field=\"description\"", html);
    }

    [Fact]
    public void TheIssuedNote_PrintsOnlyTheLinesItChanges()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        var note = CorrectionNotes.Start(data, invoice, DocumentKind.CreditNote, NoteDate);
        note.Lines[0].Quantity = 2;
        note.Lines[0].Taxable = 12_800m;
        CorrectionNotes.Figure(data, invoice, note, roundToRupees: true, Rules);
        CorrectionNotes.Issue(data, invoice, note);

        var (document, india) = CorrectionNotes.Document(data, note, editing: false, Rules)!.Value;

        Assert.Equal(["Office chair, high back"], document.LineItems.Select(l => l.Description));
        Assert.Equal(("Goods returned", "INV/26-27/0412"), (india.Reason, india.OriginalNumber));
        Assert.Equal(15_104m, document.Total);
    }

    [Theory]
    [InlineData("2027-11-30", false)]
    [InlineData("2027-12-01", true)]
    public void ACreditNoteAfter30NovemberAfterTheYear_CannotReduceGst(string date, bool withoutGst)
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        Assert.Equal(new DateTime(2027, 11, 30), CorrectionNotes.GstCutOff(data, invoice));

        var note = KothariNote(data, invoice, DateTime.Parse(date));

        Assert.Equal(withoutGst, note.WithoutGst);
        Assert.Equal(withoutGst ? 18_000m : 21_240m, note.Total);
        Assert.Equal(withoutGst ? 0 : 2, note.TaxParts.Count);
    }

    [Fact]
    public void FilingTheAnnualReturnFirst_BringsTheCutOffForward()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        data.GstFiledReturns =
        [
            new GstFiledReturn
            {
                Id = "GST-1", ReturnId = "gstr-9", Name = "GSTR-9", PeriodStart = new DateTime(2026, 4, 1), PeriodEnd = new DateTime(2027, 3, 31),
                FiledOn = new DateTime(2027, 10, 15)
            }
        ];

        Assert.Equal(new DateTime(2027, 10, 15), CorrectionNotes.GstCutOff(data, invoice));
        Assert.True(CorrectionNotes.ReducesGst(data, invoice, DocumentKind.CreditNote, new DateTime(2027, 10, 15)));
        Assert.False(CorrectionNotes.ReducesGst(data, invoice, DocumentKind.CreditNote, new DateTime(2027, 10, 16)));
        Assert.True(CorrectionNotes.ReducesGst(data, invoice, DocumentKind.DebitNote, new DateTime(2028, 1, 1)));
    }

    [Fact]
    public void ANoteWithoutGst_TakesOffWhatTheyOweButNoTax()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        var note = KothariNote(data, invoice, new DateTime(2027, 12, 1));

        CorrectionNotes.Issue(data, invoice, note);

        var credit = Assert.Single(data.Payments);
        Assert.Equal((-18_000m, 0m), (credit.Amount, credit.RefundTaxAmount!.Value));
        Assert.Equal(1_44_840m, invoice.Balance);
    }

    [Fact]
    public void APaidInvoice_KeepsTheNoteAsCredit()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        Pay(data, invoice);
        var note = KothariNote(data, invoice);
        Assert.Equal(new CorrectionNoteEffect(0m, 0m, 21_240m), CorrectionNotes.Effect(data, invoice, note));

        CorrectionNotes.Issue(data, invoice, note);

        var credit = data.Payments.Single(p => p.IsCreditNote);
        Assert.Equal(-21_240m, credit.Amount);
        Assert.Null(note.RefundPaymentId);
        Assert.Equal(0m, invoice.Balance);
    }

    [Fact]
    public void APaidInvoice_CanBeRefundedNow()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        Pay(data, invoice);
        var note = KothariNote(data, invoice);
        note.Settlement = CorrectionNoteSettlement.RefundNow;

        CorrectionNotes.Issue(data, invoice, note);

        Assert.Null(note.CreditPaymentId);
        var refund = data.Payments.Single(p => p.Id == note.RefundPaymentId);
        Assert.Equal((-21_240m, 3_240m, false), (refund.Amount, refund.RefundTaxAmount!.Value, refund.IsCreditNote));
        Assert.Equal(21_240m, invoice.AmountRefunded);
        Assert.Equal("Money was paid back for this credit note, so it can no longer be cancelled.", CorrectionNotes.CannotCancel(data, note));
    }

    [Fact]
    public void AnInvoicePaidOnline_LeavesTheRefundToThePaymentProvider()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        Pay(data, invoice).Source = PaymentSource.Online;
        var note = KothariNote(data, invoice);
        note.Settlement = CorrectionNoteSettlement.RefundNow;

        CorrectionNotes.Issue(data, invoice, note);

        Assert.True(CorrectionNotes.PaidOnline(data, invoice));
        Assert.Null(note.CreditPaymentId);
        Assert.Null(note.RefundPaymentId);
        Assert.Single(data.Payments);
    }

    [Fact]
    public void GoodsReturned_GoBackInStock()
    {
        var data = Books();
        data.GetProduct(Chair)!.TrackInventory = true;
        var item = new InventoryItem { Id = "INV-CHAIR", ProductId = Chair, InStock = 4, UnitCost = 3_000m };
        data.Inventory.Add(item);
        var invoice = KothariInvoice(data);
        var note = KothariNote(data, invoice);
        note.PutBackInStock = true;

        var issue = CorrectionNotes.Issue(data, invoice, note);

        Assert.Equal(6m, item.InStock);
        var returned = Assert.Single(data.Returns);
        Assert.Equal((returned.Id, 2m, 0), (note.ReturnId, returned.Items.Single().Quantity, returned.Items.Single().LineIndex!.Value));

        issue.Undo();
        Assert.Equal(4m, item.InStock);
        Assert.Empty(data.Returns);
        Assert.Empty(data.Payments);
        Assert.Null(data.CorrectionNotes!.FirstOrDefault());
        Assert.Equal(1_62_840m, invoice.Balance);
        Assert.Equal("CN/26-27/0010", CorrectionNotes.PeekNumber(data, DocumentKind.CreditNote, NoteDate));

        Assert.True(issue.Redo());
        Assert.Equal(6m, item.InStock);
        Assert.Equal(1_41_600m, invoice.Balance);
        Assert.Same(note, Assert.Single(data.CorrectionNotes!));
    }

    [Fact]
    public void UndoingAnIssuedNote_NeverGivesItsNumberToTheNextNote()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        var sent = KothariNote(data, invoice);
        var issue = CorrectionNotes.Issue(data, invoice, sent);
        sent.SentAt = DateTime.UtcNow;

        issue.Undo();
        var next = KothariNote(data, invoice);
        CorrectionNotes.Issue(data, invoice, next);

        Assert.Equal(("CN/26-27/0009", "CN/26-27/0010"), (sent.Number, next.Number));
        Assert.True(issue.Redo());
        Assert.Equal(2, data.CorrectionNotes!.Select(n => n.Number).Distinct().Count());
    }

    [Fact]
    public void CancellingANote_KeepsItsNumberAndPutsTheBooksBack()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        var note = KothariNote(data, invoice);
        CorrectionNotes.Issue(data, invoice, note);

        var undo = CorrectionNotes.Cancel(data, note);

        Assert.Equal(CorrectionNoteStatus.Cancelled, note.Status);
        Assert.Empty(data.Payments);
        Assert.Equal(1_62_840m, invoice.Balance);
        var numbered = new DocumentNumbering(data).NumberedDocuments().Single(d => d.Number == "CN/26-27/0009");
        Assert.True(numbered.IsCancelled);
        Assert.Equal("CN/26-27/0010", CorrectionNotes.PeekNumber(data, DocumentKind.CreditNote, NoteDate));

        undo();
        Assert.Equal(CorrectionNoteStatus.Issued, note.Status);
        Assert.Equal(1_41_600m, invoice.Balance);
    }

    [Fact]
    public void ADraft_TakesANumberButChangesNothingInTheBooks()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        var note = KothariNote(data, invoice);

        CorrectionNotes.AddDraft(data, note);

        Assert.Equal(("CN/26-27/0009", CorrectionNoteStatus.Draft), (note.Number, note.Status));
        Assert.Empty(data.Payments);
        Assert.Equal(1_62_840m, invoice.Balance);
        Assert.Equal((20m, 1_28_000m), (CorrectionNotes.Lines(data, invoice)[0].QuantityLeft, CorrectionNotes.Lines(data, invoice)[0].TaxableLeft));

        var undo = CorrectionNotes.DeleteDraft(data, note);
        Assert.Empty(data.CorrectionNotes!);
        Assert.Equal("CN/26-27/0009", CorrectionNotes.PeekNumber(data, DocumentKind.CreditNote, NoteDate));
        undo();
        Assert.Single(data.CorrectionNotes!);
    }

    [Fact]
    public void DeletingADraftThatIsNotTheLast_CancelsItSoTheSeriesHasNoGap()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        var first = KothariNote(data, invoice);
        CorrectionNotes.AddDraft(data, first);
        var second = KothariNote(data, invoice);
        CorrectionNotes.Issue(data, invoice, second);

        CorrectionNotes.DeleteDraft(data, first);

        Assert.Equal(CorrectionNoteStatus.Cancelled, first.Status);
        Assert.Equal(2, data.CorrectionNotes!.Count);
        Assert.Equal("CN/26-27/0011", CorrectionNotes.PeekNumber(data, DocumentKind.CreditNote, NoteDate));
    }

    [Fact]
    public void TheGoaDebitNote_AddsTwoBarStoolsWithIgst()
    {
        var data = Books();
        var invoice = GoaInvoice(data);
        Assert.Equal(1_21_540m, invoice.Total);
        var note = CorrectionNotes.Start(data, invoice, DocumentKind.DebitNote, new DateTime(2027, 1, 12));
        note.Reason = GstNoteReason.Mistake;
        note.Lines[1].Quantity = 2;
        note.Lines[1].Taxable = 9_000m;
        CorrectionNotes.Figure(data, invoice, note, roundToRupees: true, Rules);

        Assert.Equal(("IGST", 1_620m), (note.TaxParts.Single().Name, note.TaxParts.Single().Amount));
        Assert.Equal(10_620m, note.Total);
        Assert.Equal(new CorrectionNoteEffect(1_21_540m, 1_32_160m, 0m), CorrectionNotes.Effect(data, invoice, note));

        CorrectionNotes.Issue(data, invoice, note);

        Assert.Equal("DN/26-27/0001", note.Number);
        var sale = data.Revenues.Single(r => r.Id == note.RevenueId);
        Assert.Equal((9_000m, 1_620m, 10_620m, RevenuePaymentStatus.Unpaid), (sale.Amount, sale.TaxAmount, sale.Total, sale.PaymentStatus));
        Assert.Null(sale.InvoiceId);
        Assert.Equal("Mistake on the invoice", CorrectionNotes.ReasonText(note));
        Assert.Equal("DN/26-27/0002", CorrectionNotes.PeekNumber(data, DocumentKind.DebitNote, note.Date));
    }

    [Fact]
    public void OnlyASentTaxInvoice_CanHaveNotes()
    {
        var data = Books();
        var invoice = KothariInvoice(data);
        Assert.True(CorrectionNotes.CanCorrect(data, invoice));

        invoice.Status = InvoiceStatus.Draft;
        Assert.False(CorrectionNotes.CanCorrect(data, invoice));
        invoice.Status = InvoiceStatus.Sent;
        invoice.India!.Kind = DocumentKind.BillOfSupply;
        Assert.False(CorrectionNotes.CanCorrect(data, invoice));
    }

    private static Payment Pay(CompanyData data, Invoice invoice)
    {
        var payment = new Payment
        {
            Id = "PAY-1", InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Date = new DateTime(2026, 12, 15),
            Amount = invoice.Total, OriginalCurrency = "INR"
        };
        data.Payments.Add(payment);
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        return payment;
    }
}
