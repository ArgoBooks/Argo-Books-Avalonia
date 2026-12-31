using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>Which documents the Invoices page flags, and the before and after figures the corrective window shows.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class EInvoiceAttentionTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void ACompanyShowsTheColumn_OnlyWhereItsCountryIssuesEInvoices()
    {
        _scope.Use(EInvoiceCountry.Poland);

        Assert.True(EInvoiceAttention.Shows(EInvoicingKit.Company("Poland", EInvoiceCountry.Poland)));
        Assert.False(EInvoiceAttention.Shows(EInvoicingKit.Plain("Canada")));
        Assert.False(EInvoiceAttention.Shows(EInvoicingKit.Plain("United States")));
        Assert.False(EInvoiceAttention.Shows(null));
    }

    [Fact]
    public void Rejections_AreSplitBySystemAndCustomer_AndChecksAloneCountAsStopped()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = EInvoicingKit.Company("Poland", EInvoiceCountry.Poland);
        var first = EInvoicingKit.Invoice(data, id: "INV-1");
        var second = EInvoicingKit.Invoice(data, id: "INV-2");
        EInvoicingKit.Issue(data, first);
        EInvoicingKit.Issue(data, second);
        first.EInvoice!.Status = EInvoiceStatus.Rejected;
        first.EInvoice.Problems = [EInvoicingKit.Problem()];
        second.EInvoice!.Status = EInvoiceStatus.RejectedByCustomer;

        Assert.Equal("INV-1", Assert.Single(EInvoiceAttention.RejectedBySystem(data)).DocumentId);
        Assert.Equal("INV-2", Assert.Single(EInvoiceAttention.RejectedByCustomer(data)).DocumentId);
        Assert.True(EInvoiceAttention.StoppedByChecks(first.EInvoice));
    }

    [Fact]
    public void ADeadline_IsFlaggedADayAhead()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = EInvoicingKit.Company("Poland", EInvoiceCountry.Poland);
        var invoice = EInvoicingKit.Invoice(data);
        EInvoicingKit.Issue(data, invoice);
        invoice.EInvoice!.Status = EInvoiceStatus.WaitingToSend;
        invoice.EInvoice.Deadline = new DateTime(2027, 3, 12, 0, 0, 0, DateTimeKind.Utc);

        Assert.Empty(EInvoiceAttention.DeadlinesDue(data, new DateTime(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc)));
        Assert.Single(EInvoiceAttention.DeadlinesDue(data, new DateTime(2027, 3, 11, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void TheFigures_RunFromTheInvoiceThroughEarlierCorrections()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = EInvoicingKit.Company("Poland", EInvoiceCountry.Poland);
        var invoice = EInvoicingKit.Invoice(data);
        EInvoicingKit.Issue(data, invoice);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, EInvoicingKit.IssueDay);
        note.After![0].Quantity = 1;
        Core.Services.CorrectionNotes.FigureCorrection(data, invoice, note);

        var figures = CorrectionFigures.For(data, invoice, note);

        Assert.Equal((200m, 46m, 246m), (figures.Before.Net, figures.Before.Vat, figures.Before.Total));
        Assert.Equal((-100m, -23m, -123m), (figures.Difference.Net, figures.Difference.Vat, figures.Difference.Total));
        Assert.Equal(123m, figures.After.Total);
        Assert.False(string.IsNullOrEmpty(CorrectionFigures.PeekNumber(data, invoice, note)));
    }
}
