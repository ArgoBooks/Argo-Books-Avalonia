using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The corrective window on an invoice KSeF accepted: the four choices, the lines and totals before and after, the draft, and issuing.</summary>
public sealed class EInvoiceCorrectionModalViewModelTests : ModalViewModelTestBase, IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private bool _sent;

    public new void Dispose()
    {
        _scope.Dispose();
        base.Dispose();
    }

    private Invoice Accepted()
    {
        _scope.Use(EInvoiceCountry.Poland);
        Company.Settings.Company.Country = "Poland";
        (Company.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.Poland).Enabled = true;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Kowalski Sp. z o.o.", TaxNumber = "5260250274" });
        var invoice = EInvoicingKit.Invoice(Company);
        EInvoicingKit.Issue(Company, invoice);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        invoice.EInvoice.Ids.KsefNumber = "KSEF-1";
        Company.EInvoiceOutbox!.Clear();
        return invoice;
    }

    private EInvoiceCorrectionModalViewModel Window() => new(() => EInvoicingKit.IssueDay.AddDays(4))
    {
        RunOutbox = () =>
        {
            _sent = true;
            return Task.CompletedTask;
        }
    };

    [Fact]
    public void Opening_ShowsTheLinesAndThePolishDocument()
    {
        var invoice = Accepted();
        var window = Window();

        window.Open(Company, invoice);

        Assert.True(window.IsOpen);
        Assert.True(window.IsCreditPart);
        var row = Assert.Single(window.Rows);
        Assert.Equal(("Consulting", true), (row.Description, row.AmountsEditable));
        Assert.Equal(CorrectionDocuments.KorName, window.DocumentName);
        Assert.EndsWith("next in the series", window.NumberText);
        Assert.Contains("KSEF-1", window.LockInfo);
        Assert.Equal("Issue and send to KSeF", window.IssueButtonText);
    }

    [Fact]
    public void LoweringAQuantity_ShowsTheDifferenceAndTheCreditInTheInfoLine()
    {
        var invoice = Accepted();
        var window = Window();
        window.Open(Company, invoice);

        window.Rows[0].QuantityText = "1";

        Assert.True(window.Rows[0].IsChanged);
        Assert.True(window.Rows[0].IsLower);
        Assert.Equal(123m, window.Note!.Total);
        var total = window.Totals.Single(t => t.IsTotal);
        Assert.True(total.IsLower);
        Assert.Contains("less", window.InfoLine);
    }

    [Fact]
    public async Task Issuing_NeedsAReason_AndACreditCannotRaiseAnAmount()
    {
        var invoice = Accepted();
        var window = Window();
        window.Open(Company, invoice);
        window.Rows[0].QuantityText = "1";

        await window.IssueAndSendCommand.ExecuteAsync(null);
        Assert.True(window.HasError);

        window.ReasonText = "Returned one day";
        window.Rows[0].QuantityText = "3";
        await window.IssueAndSendCommand.ExecuteAsync(null);

        Assert.True(window.HasError);
        Assert.Empty(CorrectionNotes.For(Company, invoice.Id));
        Assert.False(_sent);
    }

    [Fact]
    public async Task IssuingACredit_NumbersAndBooksIt_AndQueuesItForKsef()
    {
        var invoice = Accepted();
        var window = Window();
        window.Open(Company, invoice);
        window.Rows[0].QuantityText = "1";
        window.ReasonText = "Returned one day";

        await window.IssueAndSendCommand.ExecuteAsync(null);

        Assert.False(window.IsOpen);
        var note = Assert.Single(CorrectionNotes.For(Company, invoice.Id));
        Assert.Equal((CorrectionNoteStatus.Issued, 123m, "Returned one day"), (note.Status, note.Total, note.ReasonText));
        Assert.NotNull(note.EInvoice);
        Assert.Equal("KSEF-1", note.OriginalSystemId);
        Assert.Single(Company.EInvoiceOutbox!);
        Assert.True(_sent);
    }

    [Fact]
    public void CancellingInFull_CreditsEveryLine()
    {
        var invoice = Accepted();
        var window = Window();
        window.Open(Company, invoice);

        window.IsCancelInFull = true;

        Assert.False(window.Rows[0].AmountsEditable);
        Assert.Equal("0", window.Rows[0].QuantityText);
        Assert.Equal(invoice.Total, window.Note!.Total);
        Assert.Equal(0m, CorrectionFigures.For(Company, invoice, window.Note).After.Total);
    }

    [Fact]
    public void ChargingMore_AddsALine()
    {
        var invoice = Accepted();
        var window = Window();
        window.Open(Company, invoice);

        window.IsChargeMore = true;
        window.AddLineCommand.Execute(null);
        var added = window.Rows[1];
        added.Description = "Extra hour";
        added.PriceText = "50";

        Assert.True(added.IsNew);
        Assert.Equal(DocumentKind.DebitNote, window.Note!.Kind);
        Assert.Equal(61.50m, window.Note.Total);
        Assert.Contains("more", window.InfoLine);
    }

    [Fact]
    public void SavingADraft_TakesNoNumber_AndReopensWithItsLines()
    {
        var invoice = Accepted();
        var window = Window();
        window.Open(Company, invoice);
        window.Rows[0].QuantityText = "1";
        window.ReasonText = "Returned one day";

        window.SaveDraftCommand.Execute(null);

        var draft = Assert.Single(CorrectionNotes.For(Company, invoice.Id));
        Assert.Equal(CorrectionNoteStatus.Draft, draft.Status);
        Assert.StartsWith("DRAFT-", draft.Id);
        Assert.Null(draft.Series);

        var again = Window();
        again.OpenNote(Company, draft);
        Assert.Equal(("1", "Returned one day"), (again.Rows[0].QuantityText, again.ReasonText));
    }

    [Theory]
    [InlineData("100", 2, "100.00")]
    [InlineData("99.5", 2, "99.50")]
    [InlineData("12.345", 2, "12.345")]
    [InlineData("1200000", 0, "1200000")]
    [InlineData("2.5", 0, "2.5")]
    public void APrice_ShowsTheCurrencysPlaces_AndNeverFewerThanItHas(string price, int fewest, string shown)
    {
        var value = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(shown.Replace(".", System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator),
            CorrectionLineRow.Amount(value, fewest));
    }
}
