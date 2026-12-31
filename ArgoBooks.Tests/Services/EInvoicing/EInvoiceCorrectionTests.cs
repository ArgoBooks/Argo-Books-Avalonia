using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using Xunit;
using static ArgoBooks.Tests.Services.EInvoicing.EInvoicingKit;

namespace ArgoBooks.Tests.Services.EInvoicing;

/// <summary>Corrective documents: each country's document for each correction (design 4.3), the figures, and issuing one through the outbox.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class EInvoiceCorrectionTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Theory]
    [InlineData(EInvoiceCountry.Poland, CorrectionKind.CreditPart, "381", "KOR", false)]
    [InlineData(EInvoiceCountry.Poland, CorrectionKind.ChargeMore, "384", "KOR", false)]
    [InlineData(EInvoiceCountry.Poland, CorrectionKind.CancelInFull, "381", "KOR", false)]
    [InlineData(EInvoiceCountry.Poland, CorrectionKind.FixDetails, "384", "KOR", false)]
    [InlineData(EInvoiceCountry.Hungary, CorrectionKind.CreditPart, "381", "MODIFY", false)]
    [InlineData(EInvoiceCountry.Hungary, CorrectionKind.ChargeMore, "384", "MODIFY", false)]
    [InlineData(EInvoiceCountry.Hungary, CorrectionKind.CancelInFull, "381", "STORNO", false)]
    [InlineData(EInvoiceCountry.Hungary, CorrectionKind.FixDetails, "384", "MODIFY", false)]
    [InlineData(EInvoiceCountry.Italy, CorrectionKind.CreditPart, "381", "TD04", false)]
    [InlineData(EInvoiceCountry.Italy, CorrectionKind.ChargeMore, "383", "TD05", false)]
    [InlineData(EInvoiceCountry.Italy, CorrectionKind.CancelInFull, "381", "TD04", false)]
    [InlineData(EInvoiceCountry.Italy, CorrectionKind.FixDetails, "381", "TD04", true)]
    [InlineData(EInvoiceCountry.Greece, CorrectionKind.CreditPart, "381", "5.1", false)]
    [InlineData(EInvoiceCountry.Greece, CorrectionKind.ChargeMore, "380", "1.1", false)]
    [InlineData(EInvoiceCountry.Greece, CorrectionKind.CancelInFull, "381", "5.1", false)]
    [InlineData(EInvoiceCountry.Greece, CorrectionKind.FixDetails, "381", "5.1", true)]
    [InlineData(EInvoiceCountry.Romania, CorrectionKind.CreditPart, "381", "381", false)]
    [InlineData(EInvoiceCountry.Romania, CorrectionKind.ChargeMore, "380", "380", false)]
    [InlineData(EInvoiceCountry.Romania, CorrectionKind.CancelInFull, "381", "381", false)]
    [InlineData(EInvoiceCountry.Romania, CorrectionKind.FixDetails, "381", "381", true)]
    [InlineData(EInvoiceCountry.Croatia, CorrectionKind.CreditPart, "381", "381", false)]
    [InlineData(EInvoiceCountry.Croatia, CorrectionKind.ChargeMore, "384", "384", false)]
    [InlineData(EInvoiceCountry.Croatia, CorrectionKind.CancelInFull, "381", "381", false)]
    [InlineData(EInvoiceCountry.Croatia, CorrectionKind.FixDetails, "384", "384", false)]
    [InlineData(EInvoiceCountry.Slovakia, CorrectionKind.CreditPart, "381", "381", false)]
    [InlineData(EInvoiceCountry.Slovakia, CorrectionKind.ChargeMore, "384", "384", false)]
    [InlineData(EInvoiceCountry.Slovakia, CorrectionKind.CancelInFull, "381", "381", false)]
    [InlineData(EInvoiceCountry.Slovakia, CorrectionKind.FixDetails, "384", "384", false)]
    [InlineData(EInvoiceCountry.Germany, CorrectionKind.CreditPart, "381", "381", false)]
    [InlineData(EInvoiceCountry.Germany, CorrectionKind.ChargeMore, "384", "384", false)]
    [InlineData(EInvoiceCountry.Germany, CorrectionKind.CancelInFull, "381", "381", false)]
    [InlineData(EInvoiceCountry.Germany, CorrectionKind.FixDetails, "384", "384", false)]
    public void EachCountry_IssuesItsOwnDocument(EInvoiceCountry country, CorrectionKind kind, string typeCode, string countryType, bool newInvoice)
    {
        var document = CorrectionDocuments.For(country, kind);

        Assert.Equal((typeCode, countryType, newInvoice), (document.TypeCode, document.CountryType, document.FollowedByNewInvoice));
        Assert.Equal(typeCode == "381" ? DocumentKind.CreditNote : DocumentKind.DebitNote, CorrectionDocuments.NoteKind(country, kind));
    }

    [Fact]
    public void ARomanianChargeMore_IsANewInvoiceStandingOnItsOwn()
    {
        Assert.False(CorrectionDocuments.For(EInvoiceCountry.Romania, CorrectionKind.ChargeMore).CitesOriginal);
        Assert.True(CorrectionDocuments.For(EInvoiceCountry.Greece, CorrectionKind.ChargeMore).CitesOriginal);
    }

    [Fact]
    public void CreditingPart_TakesOffOnlyTheChange()
    {
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Accepted(data);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        note.After![0].Quantity = 1;
        CorrectionNotes.FigureCorrection(data, invoice, note);

        var line = Assert.Single(note.Lines);
        Assert.Equal((1m, 100m), (line.Quantity, line.Taxable));
        Assert.Equal((100m, 23m, 123m), (note.Taxable, note.Tax, note.Total));
        Assert.Equal(DocumentKind.CreditNote, note.Kind);
        Assert.Equal("KSEF-1", note.OriginalSystemId);
    }

    [Fact]
    public void CancellingInFull_CreditsExactlyWhatTheInvoiceCharged()
    {
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Accepted(data);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CancelInFull, IssueDay);

        Assert.Empty(note.After!);
        Assert.Equal((invoice.TaxAmount, invoice.Total), (note.Tax, note.Total));
    }

    [Fact]
    public void ChargingMore_AddsTheNewLine()
    {
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Accepted(data);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.ChargeMore, IssueDay);
        note.After!.Add(new Core.Models.Common.LineItem { Description = "Travel", Quantity = 1, UnitPrice = 50m });
        CorrectionNotes.FigureCorrection(data, invoice, note);

        Assert.Equal(DocumentKind.DebitNote, note.Kind);
        Assert.Equal((50m, 11.5m, 61.5m), (note.Taxable, note.Tax, note.Total));
    }

    [Fact]
    public void ACreditNote_TakesTheNextInvoiceNumber_BooksAPayment_AndQueuesToSend()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);
        Issue(data, invoice);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        invoice.EInvoice.Ids.KsefNumber = "KSEF-1";
        data.EInvoiceOutbox!.Clear();

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        note.After![0].Quantity = 1;
        var issued = EInvoiceCorrections.Issue(data, invoice, note);

        Assert.False(issued.Issue.Stopped);
        Assert.Equal(("FV/2027/0002", "FV/2027/0002"), (note.Id, note.Number));
        Assert.Equal(CorrectionNoteStatus.Issued, note.Status);
        Assert.Equal(EInvoiceStatus.WaitingToSend, note.EInvoice!.Status);
        var payment = Assert.Single(data.Payments);
        Assert.True(payment.IsCreditNote);
        Assert.Equal(-123m, payment.Amount);
        var item = Assert.Single(data.EInvoiceOutbox);
        Assert.Equal((EInvoiceDocumentKind.CorrectionNote, note.Id), (item.DocumentKind, item.DocumentId));
        Assert.Null(issued.Replacement);
        Assert.False(EInvoiceLock.RefundNeedsCreditNote(data, invoice));
    }

    [Fact]
    public void ACorrectiveSeries_IsUsedWhenTheBusinessKeepsOne()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);
        Issue(data, invoice);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        new DocumentNumbering(data, EInvoiceCountry.Poland).KeepCorrectiveSeries();

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CancelInFull, IssueDay);
        EInvoiceCorrections.Issue(data, invoice, note);

        Assert.Equal("KOR/2027/0001", note.Number);
        Assert.Equal(DocumentKind.CorrectiveInvoice, note.Series!.Kind);
    }

    [Fact]
    public void FixingDetailsInItaly_CreditsTheInvoice_AndDraftsANewOne()
    {
        _scope.Use(EInvoiceCountry.Italy);
        var data = Company("Italy", EInvoiceCountry.Italy);
        var invoice = Invoice(data);
        Issue(data, invoice);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.FixDetails, IssueDay.AddDays(2));
        note.ReasonText = "Wrong buyer address";
        var issued = EInvoiceCorrections.Issue(data, invoice, note);

        Assert.Equal(invoice.Total, note.Total);
        var replacement = issued.Replacement!;
        Assert.Equal((Core.Enums.InvoiceStatus.Draft, (SeriesNumber?)null, (EInvoiceRecord?)null), (replacement.Status, replacement.Series, replacement.EInvoice));
        Assert.Equal(invoice.Id, replacement.EInvoiceDetails!.PrecedingInvoiceId);
        Assert.Equal(replacement.Id, note.ReplacementInvoiceId);
        Assert.Equal(invoice.LineItems.Count, replacement.LineItems.Count);
        Assert.Contains(replacement, data.Invoices);
    }

    [Fact]
    public void ACorrectionTheChecksStop_StaysADraftWithItsProblems_AndBooksNothing()
    {
        var module = _scope.Use(EInvoiceCountry.Poland);
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);
        Issue(data, invoice);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        module.Problems.Add(Problem());

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CancelInFull, IssueDay);
        var issued = EInvoiceCorrections.Issue(data, invoice, note);

        Assert.True(issued.Issue.Stopped);
        Assert.Equal((CorrectionNoteStatus.Draft, (SeriesNumber?)null), (note.Status, note.Series));
        Assert.StartsWith("DRAFT-", note.Id);
        Assert.Equal(EInvoiceStatus.Rejected, note.EInvoice!.Status);
        Assert.Empty(data.Payments);
        Assert.Equal("FV/2027/0002", EInvoiceIssuer.PeekNumber(data, null, IssueDay));
    }

    [Fact]
    public void ADraftCorrection_TakesNoNumber_AndCanBeThrownAway()
    {
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Accepted(data);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        EInvoiceCorrections.SaveDraft(data, note);

        Assert.Contains(note, data.CorrectionNotes!);
        Assert.Null(note.Series);
        Assert.Equal(string.Empty, note.Number);

        EInvoiceCorrections.DeleteDraft(data, note);

        Assert.Empty(data.CorrectionNotes!);
    }

    [Fact]
    public void OnlyAnInvoiceTheTaxSystemHasCanBeCorrected()
    {
        var data = Company("Poland", EInvoiceCountry.Poland);
        var invoice = Invoice(data);

        Assert.False(EInvoiceCorrections.CanCorrect(invoice));
        invoice.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Poland, Status = EInvoiceStatus.WaitingToSend };
        Assert.False(EInvoiceCorrections.CanCorrect(invoice));
        invoice.EInvoice.Status = EInvoiceStatus.Accepted;
        Assert.True(EInvoiceCorrections.CanCorrect(invoice));
        invoice.EInvoice.Status = EInvoiceStatus.Exported;
        Assert.True(EInvoiceCorrections.CanCorrect(invoice));
    }

    private static Core.Models.Transactions.Invoice Accepted(Core.Data.CompanyData data)
    {
        var invoice = Invoice(data);
        invoice.InvoiceNumber = "FV/2027/0001";
        invoice.Series = new SeriesNumber { Kind = DocumentKind.Invoice, Year = 2027, Number = 1 };
        invoice.Status = Core.Enums.InvoiceStatus.Sent;
        invoice.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Poland, Status = EInvoiceStatus.Accepted, Ids = new EInvoiceIdentifiers { KsefNumber = "KSEF-1" } };
        data.Invoices.Add(invoice);
        return invoice;
    }
}
