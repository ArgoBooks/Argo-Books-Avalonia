using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>What the Document numbers window edits, on the sample company after its December invoices INV/26-27/0398 to 0461.</summary>
public class DocumentNumbersEditorTests
{
    private static readonly DateTime Today = new(2027, 1, 15);

    private static CompanyData Sample()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        for (var n = 398; n <= 461; n++)
            Add(data, IndiaDocumentKind.TaxInvoice, "INV", n);
        Add(data, IndiaDocumentKind.CreditNote, "CN", 9);
        Add(data, IndiaDocumentKind.SelfInvoice, "SI", 10);
        Add(data, IndiaDocumentKind.SelfInvoice, "SI", 11);
        Add(data, IndiaDocumentKind.PaymentVoucher, "PV", 10);
        Add(data, IndiaDocumentKind.PaymentVoucher, "PV", 11);
        return data;
    }

    private static void Add(CompanyData data, IndiaDocumentKind kind, string prefix, int number)
    {
        var printed = DocumentNumbering.Format(prefix + "/{FY}/{0000}", 2026, number);
        data.Invoices.Add(new Invoice
        {
            Id = printed,
            InvoiceNumber = printed,
            IssueDate = new DateTime(2026, 12, 20),
            Status = InvoiceStatus.Sent,
            Series = new SeriesNumber { Kind = kind, Year = 2026, Number = number }
        });
    }

    [Fact]
    public void TheWindow_ListsEachSeriesWithItsNextNumber()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);

        Assert.Equal(["Tax invoice", "Bill of supply", "Credit note", "Debit note", "Self-invoice", "Payment voucher"],
            editor.Rows.Select(r => r.Document));
        Assert.Equal(["INV/26-27/0462", "BOS/26-27/0001", "CN/26-27/0010", "DN/26-27/0001", "SI/26-27/0012", "PV/26-27/0012"],
            editor.Rows.Select(r => r.NextNumber));
        Assert.True(editor.RestartEachApril);
        Assert.True(editor.CanSave);
    }

    [Fact]
    public void APatternTooLongForGst_ShowsWhyAndCantBeSaved()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);

        editor.Rows[0].Pattern = "INVOICE/{FY}/{0000}";

        Assert.Equal("INVOICE/26-27/0462 would be 18 characters. GST allows 16.", editor.Rows[0].Error);
        Assert.False(editor.CanSave);
        Assert.False(editor.Save());
    }

    [Fact]
    public void ANextNumberAlreadyUsed_IsRefused()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);

        editor.Rows[0].Next = 461;

        Assert.Equal("INV/26-27/0461 is already used.", editor.Rows[0].Error);
        Assert.False(editor.CanSave);
    }

    [Fact]
    public void FixingTheProblem_LetsItSaveAgain()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);
        editor.Rows[0].Pattern = "INV/{FY}";
        Assert.False(editor.CanSave);

        editor.Rows[0].Pattern = "INV/{FY}/{0000}";

        Assert.Null(editor.Rows[0].Error);
        Assert.True(editor.CanSave);
    }

    [Fact]
    public void TurningOffTheAprilRestart_AsksForNoYear()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);
        editor.Rows[3].Pattern = "DN-{0000}";
        Assert.True(editor.Rows[3].HasError);

        editor.RestartEachApril = false;

        Assert.False(editor.Rows[3].HasError);
        Assert.True(editor.CanSave);
    }

    [Fact]
    public void Saving_WritesThePatternAndTheNextNumber()
    {
        var data = Sample();
        var editor = new DocumentNumbersEditor(data, Today);
        editor.Rows[0].Pattern = "DH/{FY}/{0000}";
        editor.Rows[0].Next = 500;

        Assert.True(editor.Save());

        var numbering = new DocumentNumbering(data);
        Assert.Equal("DH/{FY}/{0000}", numbering.PatternOf(IndiaDocumentKind.TaxInvoice));
        Assert.Equal("DH/26-27/0500", numbering.Peek(IndiaDocumentKind.TaxInvoice, Today));
        Assert.Equal("CN/26-27/0010", numbering.Peek(IndiaDocumentKind.CreditNote, Today));
    }

    [Fact]
    public void SavingWithNothingChanged_LeavesTheCompanyAlone()
    {
        var data = Sample();

        Assert.False(new DocumentNumbersEditor(data, Today).Save());
        Assert.Null(data.Settings.DocumentSeries);
    }
}
