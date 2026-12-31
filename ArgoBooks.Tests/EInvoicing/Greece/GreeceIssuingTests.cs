using System.Net;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Greek;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Greece.GreeceTestKit;

namespace ArgoBooks.Tests.EInvoicing.Greece;

[Collection(EInvoicingStaticsCollection.Name)]
public sealed class GreeceIssuingTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public GreeceIssuingTests() => EInvoicingRelease.Set(EInvoiceCountry.Greece, true);

    public void Dispose() => _scope.Dispose();

    private static (Core.Data.CompanyData Data, Core.Models.Transactions.Invoice Invoice) Issued(bool accepted = true)
    {
        var data = Company();
        var invoice = Invoice(data);
        var issue = EInvoicingKit.Issue(data, invoice);
        Assert.NotNull(issue.Record);
        if (accepted)
        {
            invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
            invoice.EInvoice.Ids.Mark = Mark;
        }
        return (data, invoice);
    }

    [Fact]
    public void GreeceStaysOff_UntilTheOwnersLiveTest()
    {
        _scope.Dispose();
        Assert.False(EInvoicingRelease.Greece);
        EInvoicingRelease.Set(EInvoiceCountry.Greece, true);
    }

    [Fact]
    public void AnInvoice_IsIssuedAsGoblWaitingToGoToInvopop()
    {
        var (data, invoice) = Issued(accepted: false);
        var record = invoice.EInvoice!;

        Assert.Equal(EInvoiceFormat.Gobl, record.Format);
        Assert.Equal(EInvoiceRouteKind.Provider, record.Route);
        Assert.Equal(EInvoiceStatus.WaitingToSend, record.Status);
        Assert.Equal(("INV/2027/0001", "INV_2027_0001.json"), (invoice.InvoiceNumber, record.FileName));
        Assert.Equal("1.1", (string?)Gobl(record.File!)["tax"]!["ext"]!["gr-mydata-invoice-type"]);
        Assert.Contains(data.EInvoiceOutbox!, i => i.DocumentId == invoice.Id && i.Action == EInvoiceOutboxAction.Send);
    }

    [Fact]
    public void CreditingPart_IsA51CitingTheMark()
    {
        var (data, invoice) = Issued();
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(1));
        note.After![0].Quantity = 1;

        var issued = EInvoiceCorrections.Issue(data, invoice, note);

        Assert.Equal("5.1", issued.Issue.Document!.Country.Greece!.InvoiceType);
        var gobl = Gobl(note.EInvoice!.File!);
        Assert.Equal("credit-note", (string?)gobl["type"]);
        Assert.Equal("5.1", (string?)gobl["tax"]!["ext"]!["gr-mydata-invoice-type"]);
        var preceding = gobl["preceding"]![0]!;
        Assert.Equal(("iapr-mark", Mark), ((string?)preceding["stamps"]![0]!["prv"], (string?)preceding["stamps"]![0]!["val"]));
        Assert.Equal(("INV/2027", "0001"), ((string?)preceding["series"], (string?)preceding["code"]));
        var line = gobl["lines"]!.AsArray().Single();
        Assert.Equal("40.00", (string?)line!["item"]!["price"]);
        Assert.Equal("1.00", (string?)line["quantity"]);
    }

    [Fact]
    public void ChargingMore_IsASupplementary16WithOnlyWhatIsAdded()
    {
        var (data, invoice) = Issued();
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.ChargeMore, IssueDay.AddDays(1));
        note.After![0].Quantity = 3;

        EInvoiceCorrections.Issue(data, invoice, note);

        var gobl = Gobl(note.EInvoice!.File!);
        Assert.Equal("other", (string?)gobl["type"]);
        Assert.Equal("1.6", (string?)gobl["tax"]!["ext"]!["gr-mydata-invoice-type"]);
        Assert.Equal(Mark, (string?)gobl["preceding"]![0]!["stamps"]![0]!["val"]);
        var line = gobl["lines"]!.AsArray().Single();
        Assert.Equal(("1.00", "40.00"), ((string?)line!["quantity"], (string?)line["item"]!["price"]));
    }

    [Fact]
    public void AConsumersCreditNote_Is114()
    {
        var data = Company();
        data.Customers[0].CompanyName = null;
        data.Customers[0].TaxNumber = null;
        var invoice = Invoice(data);
        EInvoicingKit.Issue(data, invoice);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        invoice.EInvoice.Ids.Mark = Mark;
        Assert.Equal("11.1", (string?)Gobl(invoice.EInvoice.File!)["tax"]!["ext"]!["gr-mydata-invoice-type"]);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CancelInFull, IssueDay.AddDays(1));
        EInvoiceCorrections.Issue(data, invoice, note);

        var gobl = Gobl(note.EInvoice!.File!);
        Assert.Equal("11.4", (string?)gobl["tax"]!["ext"]!["gr-mydata-invoice-type"]);
        Assert.Equal(["simplified"], gobl["$tags"]!.AsArray().Select(t => t!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task TheOutbox_SendsPollsAndQueuesTheIncomeClassification()
    {
        var (data, invoice) = Issued(accepted: false);
        var fake = new FakeGreece()
            .On("PUT /silo/v1/entries", "{}", HttpStatusCode.Created)
            .On("PUT /transform/v1/jobs", Text("Invopop", "job-completed.json"))
            .On("POST /SendIncomeClassification", Text("MyData", "classification-success.xml"));
        var outbox = new EInvoiceOutboxService(_scope.Clock, fake.Client());

        await outbox.RunAsync(data);
        Assert.Equal(EInvoiceStatus.Accepted, invoice.EInvoice!.Status);
        Assert.Equal(Mark, invoice.EInvoice.Ids.Mark);
        Assert.Contains(data.EInvoiceOutbox!, i => i.Action == EInvoiceOutboxAction.FollowUp && i.FollowUp == GreeceRoute.IncomeClassification);

        await outbox.RunAsync(data);
        Assert.Empty(data.EInvoiceOutbox!);
        Assert.Contains(invoice.EInvoice.History, h => h.Text == GreekMessages.IncomeClassified);
        Assert.Single(fake.To("POST /SendIncomeClassification"));
    }
}
