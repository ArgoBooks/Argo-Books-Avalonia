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
        Assert.Null(editor.Save());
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

        Assert.NotNull(editor.Save());

        var numbering = new DocumentNumbering(data);
        Assert.Equal("DH/{FY}/{0000}", numbering.PatternOf(IndiaDocumentKind.TaxInvoice));
        Assert.Equal("DH/26-27/0500", numbering.Peek(IndiaDocumentKind.TaxInvoice, Today));
        Assert.Equal("CN/26-27/0010", numbering.Peek(IndiaDocumentKind.CreditNote, Today));
    }

    [Fact]
    public void SavingWithNothingChanged_LeavesTheCompanyAlone()
    {
        var data = Sample();

        Assert.Null(new DocumentNumbersEditor(data, Today).Save());
        Assert.Null(data.Settings.DocumentSeries);
    }

    [Fact]
    public void TheIntro_FollowsTheAprilChoice()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);
        Assert.Equal("Each kind of document has its own series. Numbers start again at 1 every April.", editor.Intro);

        editor.RestartEachApril = false;

        Assert.Equal("Each kind of document has its own series. Numbers carry on from one year to the next.", editor.Intro);
    }

    [Fact]
    public void TheNextNumberBox_ShowsTheNumberInFull()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);

        Assert.Equal("INV/26-27/0462", editor.Rows[0].NextText);
    }

    [Fact]
    public void TypingTheWholeNextNumber_MovesTheSeriesOn()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);

        editor.Rows[0].NextText = "INV/26-27/0500";

        Assert.Equal(500, editor.Rows[0].Next);
        Assert.Equal("INV/26-27/0500", editor.Rows[0].NextNumber);
        Assert.True(editor.CanSave);
    }

    [Fact]
    public void TypingOnlyTheRunningNumber_ShowsTheWholeNumberOnceTheBoxIsLeft()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);
        var row = editor.Rows[0];

        row.NextText = "500";
        Assert.Equal("500", row.NextText);

        row.ShowNextInFull();

        Assert.Equal(500, row.Next);
        Assert.Equal("INV/26-27/0500", row.NextText);
    }

    [Fact]
    public void TypingSomethingThatIsNotANumber_AsksForOne()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);
        var row = editor.Rows[0];

        row.NextText = "INV-500";
        row.ShowNextInFull();

        Assert.Equal("INV-500", row.NextText);
        Assert.Equal("Type the next number like INV/26-27/0462, or only its running number.", row.Error);
        Assert.True(row.NextHasError);
        Assert.False(row.PatternHasError);
        Assert.False(editor.CanSave);
    }

    [Fact]
    public void ANextNumberAlreadyUsed_MarksTheNextNumberBox()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);

        editor.Rows[0].NextText = "461";

        Assert.Equal("INV/26-27/0461 is already used.", editor.Rows[0].Error);
        Assert.True(editor.Rows[0].NextHasError);
        Assert.False(editor.Rows[0].PatternHasError);
    }

    [Fact]
    public void APatternProblem_MarksThePatternBox()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);

        editor.Rows[0].Pattern = "INVOICE/{FY}/{0000}";

        Assert.True(editor.Rows[0].PatternHasError);
        Assert.False(editor.Rows[0].NextHasError);
    }

    [Fact]
    public void ChangingThePattern_ShowsTheNextNumberInIt()
    {
        var editor = new DocumentNumbersEditor(Sample(), Today);
        editor.Rows[0].NextText = "nonsense";

        editor.Rows[0].Pattern = "TI/{FY}/{0000}";

        Assert.Equal("TI/26-27/0462", editor.Rows[0].NextText);
        Assert.Null(editor.Rows[0].Error);
    }

    [Fact]
    public void UndoingASave_PutsThePatternAndTheNextNumberBack()
    {
        var data = Sample();
        var editor = new DocumentNumbersEditor(data, Today);
        editor.Rows[0].Pattern = "DH/{FY}/{0000}";
        editor.Rows[0].Next = 500;
        editor.RestartEachApril = false;
        editor.Rows[3].Pattern = "DN-{0000}";
        var change = editor.Save()!;

        change.Undo();

        var numbering = new DocumentNumbering(data);
        Assert.Equal("INV/{FY}/{0000}", numbering.PatternOf(IndiaDocumentKind.TaxInvoice));
        Assert.Equal("INV/26-27/0462", numbering.Peek(IndiaDocumentKind.TaxInvoice, Today));
        Assert.Equal("DN/{FY}/{0000}", numbering.PatternOf(IndiaDocumentKind.DebitNote));
        Assert.True(numbering.RestartEachApril);
    }

    [Fact]
    public void RedoingASave_MakesTheChangeAgain()
    {
        var data = Sample();
        var editor = new DocumentNumbersEditor(data, Today);
        editor.Rows[0].Pattern = "DH/{FY}/{0000}";
        editor.Rows[0].Next = 500;
        var change = editor.Save()!;
        change.Undo();

        change.Redo();

        Assert.Equal("DH/26-27/0500", new DocumentNumbering(data).Peek(IndiaDocumentKind.TaxInvoice, Today));
    }

    [Fact]
    public void UndoingASave_KeepsTheSeriesPlace_WhenItHasNumberedADocumentSince()
    {
        var data = Sample();
        var editor = new DocumentNumbersEditor(data, Today);
        editor.Rows[0].Next = 500;
        var change = editor.Save()!;
        new DocumentNumbering(data).Claim(IndiaDocumentKind.TaxInvoice, Today);

        change.Undo();

        Assert.Equal("INV/26-27/0501", new DocumentNumbering(data).Peek(IndiaDocumentKind.TaxInvoice, Today));
    }
}
