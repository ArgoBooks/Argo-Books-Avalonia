using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Italian;

[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ItalySelfInvoiceIssuingTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly bool _pec = EInvoicingRelease.ItalyPec;

    public ItalySelfInvoiceIssuingTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Italy, true);
        EInvoicingRelease.ItalyPec = false;
        EInvoiceModules.Override(EInvoiceCountry.Italy, ItalyTestData.Module());
    }

    public void Dispose()
    {
        EInvoicingRelease.ItalyPec = _pec;
        EInvoiceModules.Override(EInvoiceCountry.Italy, null);
        _scope.Dispose();
    }

    private static (CompanyData Data, Expense Purchase) Purchase(string supplierCountry = "France", string id = "EXP-1")
    {
        var (data, _) = ItalyTestData.Company();
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-1", Name = "Cloudy SAS", TaxNumber = supplierCountry == "France" ? "FR40303265045" : "IT" + ItalyTestData.CustomerPartitaIva,
            Address = new Address { Street = "1 rue de Rivoli", City = "Paris", ZipCode = "75001", Country = supplierCountry }
        });
        var purchase = Expense(id);
        data.Expenses.Add(purchase);
        return (data, purchase);
    }

    private static Expense Expense(string id) => new()
    {
        Id = id, SupplierId = "SUP-1", Date = new DateTime(2027, 3, 3), ReferenceNumber = "F-2027-118", OriginalCurrency = "EUR",
        TaxCodeId = "IT:reverse-charge-purchase", Amount = 100m, Total = 100m,
        LineItems = [new LineItem { Description = "Hosting marzo", Quantity = 1, UnitPrice = 100m }]
    };

    private static EInvoiceSelfInvoiceIssue Issue(CompanyData data, Expense purchase, string type = "TD17") =>
        EInvoiceIssuer.IssueSelfInvoice(data, purchase, type, ItalyTestData.Rules)!;

    [Fact]
    public void Issue_NumbersItsOwnSeriesAndKeepsTheFileOnTheExpense()
    {
        var (data, purchase) = Purchase();
        Assert.True(EInvoiceIssuer.SelfInvoiceApplies(data, purchase));
        Assert.Equal("TD17", EInvoiceIssuer.SuggestedSelfInvoiceType(data, purchase));

        var issue = Issue(data, purchase);

        Assert.False(issue.Stopped);
        var self = purchase.SelfInvoice!;
        Assert.Equal(("TD17", "AF/2027/0001", new DateTime(2027, 3, 3)), (self.DocumentType, self.Number, self.IssueDate));
        Assert.Equal(EInvoiceStatus.Exported, self.Record!.Status);
        Assert.Equal(new DateTime(2027, 4, 15).AddDays(1).AddTicks(-1), self.Record.Deadline);
        Assert.Empty(ItalyTestData.Validate(self.Record.File!));
        var root = XDocument.Load(new MemoryStream(self.Record.File!)).Root!;
        Assert.Equal("TD17", root.Descendants("TipoDocumento").Single().Value);
        Assert.Equal("AF/2027/0001", root.Descendants("Numero").First().Value);
        Assert.Equal("22.00", root.Descendants("DatiRiepilogo").Single().Element("Imposta")!.Value);
        Assert.Empty(data.EInvoiceOutbox ?? []);
        Assert.False(EInvoiceIssuer.SelfInvoiceApplies(data, purchase));

        var second = Expense("EXP-2");
        data.Expenses.Add(second);
        Assert.Equal("AF/2027/0002", Issue(data, second).SelfInvoice.Number);
        Assert.Equal("FT/2027/0001", new DocumentNumbering(data, EInvoiceCountry.Italy).Peek(DocumentKind.Invoice, new DateTime(2027, 3, 10)));
    }

    [Fact]
    public void Issue_SendsARejectedSelfInvoiceAgainUnderItsNumberAndDate()
    {
        var (data, purchase) = Purchase();
        Issue(data, purchase);
        purchase.SelfInvoice!.Record!.Status = EInvoiceStatus.Rejected;
        purchase.Date = new DateTime(2027, 3, 5);

        var again = Issue(data, purchase);

        Assert.Equal(("AF/2027/0001", new DateTime(2027, 3, 3)), (again.SelfInvoice.Number, again.SelfInvoice.IssueDate));
        Assert.Equal(2, again.SelfInvoice.Record!.FileCount);
    }

    [Fact]
    public void Issue_StoppedByChecksKeepsTheProblemsAndTakesNoNumber()
    {
        var (data, purchase) = Purchase();
        purchase.OriginalCurrency = "USD";

        var stopped = Issue(data, purchase);

        Assert.True(stopped.Stopped);
        Assert.Equal("ARGO-IT-SELF-CURRENCY", purchase.SelfInvoice!.Record!.Problems.Single().Code);
        Assert.Equal(EInvoiceStatus.Rejected, purchase.SelfInvoice.Record.Status);
        Assert.NotNull(purchase.SelfInvoice.Record.Deadline);

        purchase.OriginalCurrency = "EUR";
        Assert.Equal("AF/2027/0001", Issue(data, purchase).SelfInvoice.Number);
    }

    [Fact]
    public void SelfInvoice_IsOnlyForAPurchaseFromAbroad()
    {
        var (data, purchase) = Purchase("Italy");

        Assert.False(EInvoiceIssuer.SelfInvoiceShows(data, purchase));
        Assert.Null(EInvoiceIssuer.IssueSelfInvoice(data, purchase, "TD17"));

        var canada = EInvoicingKit.Plain("Canada");
        canada.Suppliers.Add(new Supplier { Id = "SUP-1", Name = "Cloudy SAS", Address = new Address { Country = "France" } });
        Assert.False(EInvoiceIssuer.SelfInvoiceShows(canada, Expense("EXP-9")));
    }

    [Fact]
    public async Task Issue_ThroughPecIsQueuedAndTheOutboxSendsIt()
    {
        var module = _scope.Use(EInvoiceCountry.Italy);
        EInvoicingRelease.ItalyPec = true;
        var (data, purchase) = Purchase();
        ItalyTestData.Settings(data).Route = EInvoiceRouteChoice.Live;

        Issue(data, purchase);

        Assert.Equal(EInvoiceStatus.WaitingToSend, purchase.SelfInvoice!.Record!.Status);
        var item = Assert.Single(data.EInvoiceOutbox!);
        Assert.Equal((EInvoiceDocumentKind.SelfInvoice, "EXP-1"), (item.DocumentKind, item.DocumentId));

        await new EInvoiceOutboxService(_scope.Clock).RunAsync(data);

        var sent = Assert.Single(module.Route.Sent);
        Assert.Equal(EInvoiceDocumentKind.SelfInvoice, sent.Kind);
        Assert.Equal("TD17", sent.Document.Country.Italy!.DocumentType);
        Assert.Equal(EInvoiceStatus.Accepted, purchase.SelfInvoice.Record.Status);
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Fact]
    public async Task Outbox_WarnsOfASelfInvoiceDeadline()
    {
        var (data, purchase) = Purchase();
        Issue(data, purchase);
        data.EInvoiceOutbox = [new EInvoiceOutboxItem { DocumentKind = EInvoiceDocumentKind.SelfInvoice, DocumentId = "OTHER", Country = EInvoiceCountry.Italy }];
        _scope.Clock.Now = new DateTimeOffset(2027, 4, 15, 9, 0, 0, TimeSpan.Zero);

        var pass = await new EInvoiceOutboxService(_scope.Clock).RunAsync(data);

        var warning = Assert.Single(pass.Warnings);
        Assert.Equal((EInvoiceDocumentKind.SelfInvoice, "AF/2027/0001"), (warning.Kind, warning.Number));
    }

    [Fact]
    public void Deadline_IsTheFifteenthOfTheNextMonth()
    {
        Assert.Equal(new DateTime(2028, 1, 15).AddDays(1).AddTicks(-1), EInvoiceDeadlines.SelfInvoice(new DateTime(2027, 12, 20)));
    }
}
