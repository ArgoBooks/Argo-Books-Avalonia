using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Greek;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Greece.GreeceTestKit;

namespace ArgoBooks.Tests.EInvoicing.Greece;

/// <summary>A Greek business from issuing to its MARK through Invopop, with a 5.1 credit note and a supplier's invoice fetched from myDATA.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class GreeceEndToEndTests : IDisposable
{
    private const string Uid = "EB1CF2137764B0D534885F361365C39A32C0205A";
    private const string CreditMark = "400001929816941";
    private const string CreditUid = "5D0A3C1E7B9F2468ACE13579BDF02468ACE13579";

    private readonly EInvoicingScope _scope = new();

    public GreeceEndToEndTests() => EInvoicingRelease.Set(EInvoiceCountry.Greece, true);

    public void Dispose() => _scope.Dispose();

    /// <summary>Invopop's answers for one document: the silo entry stored, then the job finished with myDATA's stamps, then the income classification recorded.</summary>
    private static void Answer(FakeGreece fake, string job) => fake
        .On("PUT /silo/v1/entries", "{}", HttpStatusCode.Created)
        .On("PUT /transform/v1/jobs", job)
        .On("POST /SendIncomeClassification", Text("MyData", "classification-success.xml"));

    [Fact]
    public async Task AnInvoiceAndItsCreditNoteGetTheirMarksAndASupplierInvoiceBecomesAnExpense()
    {
        var data = Company();
        var invoice = Invoice(data);
        var fake = new FakeGreece();
        Answer(fake, Text("Invopop", "job-completed.json"));
        var outbox = new EInvoiceOutboxService(_scope.Clock, fake.Client());

        var record = EInvoicingKit.Issue(data, invoice).Record!;
        Assert.Equal((EInvoiceRouteKind.Provider, EInvoiceFormat.Gobl, EInvoiceStatus.WaitingToSend), (record.Route, record.Format, record.Status));
        await outbox.RunAsync(data);

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal((Mark, Uid, "792F62ADE1B5E4CCBC8FFA787258CC68E90B817B", "https://test.vs.gr/iv/invoice/10cc0a7d90a1c9470190a634ec19073e"),
            (record.Ids.Mark, record.Ids.Uid, record.Ids.AuthenticationCode, record.Ids.QrUrl));
        Assert.StartsWith("ΙΛΥΔΑ ΠΛΗΡΟΦΟΡΙΚΗ Α.Ε.", record.Ids.ProviderName);
        Assert.True(EInvoiceLock.IsLocked(invoice));
        var sentInvoice = JsonNode.Parse(Assert.Single(fake.To("PUT /silo/v1/entries")).Body)!["data"]!;
        Assert.Equal("1.1", (string?)sentInvoice["tax"]!["ext"]!["gr-mydata-invoice-type"]);
        Assert.Equal(BuyerAfm, (string?)sentInvoice["customer"]!["tax_id"]!["code"]);

        await outbox.RunAsync(data);
        Assert.Contains(record.History, h => h.Text == GreekMessages.IncomeClassified);
        Assert.Empty(data.EInvoiceOutbox!);
        Assert.Equal(EInvoiceStatus.Accepted, record.Status);

        Assert.True(EInvoiceCorrections.CanCorrect(invoice));
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(1));
        note.After![0].Quantity = 1;
        var issued = EInvoiceCorrections.Issue(data, invoice, note);
        Assert.False(issued.Issue.Stopped);
        Assert.Equal("5.1", issued.Issue.Document!.Country.Greece!.InvoiceType);
        var credit = note.EInvoice!;
        Answer(fake, Text("Invopop", "job-completed.json").Replace(Mark, CreditMark).Replace(Uid, CreditUid));

        await outbox.RunAsync(data);

        Assert.Equal(EInvoiceStatus.Accepted, credit.Status);
        Assert.Equal((CreditMark, CreditUid), (credit.Ids.Mark, credit.Ids.Uid));
        Assert.True(EInvoiceLock.IsLocked(note));
        var sentCredit = JsonNode.Parse(fake.To("PUT /silo/v1/entries").Last().Body)!["data"]!;
        Assert.Equal("5.1", (string?)sentCredit["tax"]!["ext"]!["gr-mydata-invoice-type"]);
        Assert.Equal(Mark, (string?)sentCredit["preceding"]![0]!["stamps"]![0]!["val"]);
        Assert.Equal(Mark, record.Ids.Mark);

        await outbox.RunAsync(data);
        Assert.Contains(credit.History, h => h.Text == GreekMessages.IncomeClassified);
        Assert.Empty(data.EInvoiceOutbox!);

        fake.On("GET /RequestDocs", Text("MyData", "request-doc-response.xml"));
        var pass = await outbox.RunAsync(data, fetchNow: true);

        Assert.Equal(1, pass.IncomingAdded);
        var item = Assert.Single(data.IncomingEInvoices!);
        Assert.Equal(("400009898954545", "Ακμή ΑΕ", "EL888888888", "A-101", 6000m), (item.SystemId, item.SupplierName, item.SupplierTaxId, item.Number, item.Total));
        Assert.Equal(EInvoiceSourceFormat.MyData, item.Format);

        var added = IncomingExpenses.Add(data, item, new IncomingExpenseChoices(), Options.Rules, (_, _) => 1.08m);
        var expense = added.Expense;
        Assert.Equal(("Ακμή ΑΕ", "EL888888888"), (added.NewSupplier!.Name, added.NewSupplier.TaxNumber));
        Assert.Equal(("28ης Οκτωβρίου 54A", "Ηράκλειο", "44458"), (added.NewSupplier.Address.Street, added.NewSupplier.Address.City, added.NewSupplier.Address.ZipCode));
        Assert.Equal(added.NewSupplier.Id, expense.SupplierId);
        var line = Assert.Single(expense.LineItems);
        Assert.Equal((1m, 5000m), (line.Quantity, line.UnitPrice));
        Assert.Equal((5000m, 1200m), (expense.Amount, expense.TaxAmount));
        Assert.Equal(("A-101", new DateTime(2020, 4, 8)), (expense.ReferenceNumber, expense.Date));
        Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, item.Status);
    }
}
