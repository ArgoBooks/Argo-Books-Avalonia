using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// A Canadian or US company, with every e-invoicing country switched on, goes through every invoice
/// path exactly as before: no record, no outbox item, no new number, no new section or button.
/// </summary>
public sealed class EInvoicingElsewhereTests : ModalViewModelTestBase, IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly List<Invoice> _corrected = [];
    private readonly Action<Invoice>? _priorCorrection = App.OpenEInvoiceCorrection;
    private readonly List<FakeModule> _modules = [];

    public EInvoicingElsewhereTests()
    {
        App.OpenEInvoiceCorrection = _corrected.Add;
        foreach (var country in EInvoiceCountries.All)
            _modules.Add(_scope.Use(country));
    }

    public new void Dispose()
    {
        App.OpenEInvoiceCorrection = _priorCorrection;
        _scope.Dispose();
        base.Dispose();
    }

    public static TheoryData<string> Countries() => ["Canada", "United States"];

    [Theory]
    [MemberData(nameof(Countries))]
    public async Task SendingFromTheInvoiceWindow_WorksAsBefore(string country)
    {
        var portal = new PortalStub();
        using var _ = UsePortal(portal);
        var vm = NewInvoice(country);

        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);

        Assert.False(vm.HasSendError, vm.SendErrorMessage);
        var invoice = Assert.Single(Company.Invoices);
        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Equal(IdGenerator.FormatInvoiceNumber(1), invoice.InvoiceNumber);
        AssertUntouched(invoice);
        var published = Assert.Single(portal.Bodies);
        Assert.DoesNotContain("data-einvoice", published);
        Assert.DoesNotContain("EInvoiceMarks", published);
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public async Task ADraft_IsSavedEditedAndThenSent_AsBefore(string country)
    {
        var portal = new PortalStub();
        using var _ = UsePortal(portal);
        var vm = NewInvoice(country);

        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        var draft = Assert.Single(Company.Invoices);
        Assert.Equal((InvoiceStatus.Draft, IdGenerator.FormatInvoiceNumber(1)), (draft.Status, draft.InvoiceNumber));
        AssertUntouched(draft);

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = draft.Id });
        Assert.True(vm.IsCreateEditModalOpen);
        vm.LineItems[0].UnitPrice = 250m;
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        Assert.Equal((InvoiceStatus.Draft, 250m), (draft.Status, Assert.Single(draft.LineItems).UnitPrice));
        AssertUntouched(draft);

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = draft.Id });
        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);

        Assert.Same(draft, Assert.Single(Company.Invoices));
        Assert.Equal((InvoiceStatus.Sent, IdGenerator.FormatInvoiceNumber(1)), (draft.Status, draft.InvoiceNumber));
        AssertUntouched(draft);
        Assert.Empty(_corrected);
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void ASentInvoice_IsNotLocked_AndOpensNoCorrectiveWindow(string country)
    {
        var invoice = Sent(country);
        var vm = new InvoiceModalsViewModel();

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = invoice.Id });

        Assert.False(vm.IsCreateEditModalOpen);
        Assert.Empty(_corrected);
        Assert.False(EInvoiceLock.IsLocked(invoice));
        Assert.False(EInvoiceLock.ReopensForEditing(invoice));
        Assert.False(EInvoiceCorrections.CanCorrect(invoice));
        Assert.False(EInvoiceLock.RefundNeedsCreditNote(Company, invoice));
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void CancellingASentInvoice_StillWorksWithUndo(string country)
    {
        var invoice = Sent(country);

        new InvoiceModalsViewModel().CancelInvoice(invoice);
        Assert.Equal(InvoiceStatus.Cancelled, invoice.Status);
        AssertUntouched(invoice);

        Undo();

        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Equal(IdGenerator.FormatInvoiceNumber(1), invoice.InvoiceNumber);
        Assert.Empty(_corrected);
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void RecurringInvoices_AreMadeAsBefore(string country)
    {
        Company.Settings.Company.Country = country;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Maple Leaf Supplies", Email = "billing@maple.test" });
        Company.RecurringInvoices.Add(new RecurringInvoice
        {
            Id = "REC-INV-00001", CustomerId = "CUS-1", Frequency = Frequency.Monthly, StartDate = new DateTime(2027, 1, 10),
            NextInvoiceDate = new DateTime(2027, 1, 10), PaymentTerms = "Net 30",
            Template = new Invoice
            {
                CustomerId = "CUS-1", OriginalCurrency = "USD", Subtotal = 100m, Total = 100m,
                LineItems = [new LineItem { Description = "Retainer", Quantity = 1, UnitPrice = 100m }]
            }
        });

        var made = RecurringInvoiceService.GenerateDueInvoices(Company, new DateTime(2027, 3, 10));

        Assert.Equal(3, made.Count);
        Assert.Equal(Enumerable.Range(1, 3).Select(IdGenerator.FormatInvoiceNumber), made.Select(i => i.InvoiceNumber));
        Assert.All(made, invoice =>
        {
            Assert.Equal(InvoiceStatus.Draft, invoice.Status);
            Assert.Null(invoice.Series);
            AssertUntouched(invoice);
        });
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void AQuote_BecomesADraftInvoice_AsBefore(string country)
    {
        Company.Settings.Company.Country = country;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Maple Leaf Supplies", Email = "billing@maple.test" });
        var quote = new Quote
        {
            Id = "QUO-2027-00001", QuoteNumber = "#QUO-2027-00001", CustomerId = "CUS-1", Status = QuoteStatus.Accepted,
            IssueDate = new DateTime(2027, 3, 1), ValidUntil = new DateTime(2027, 3, 31), OriginalCurrency = "USD",
            LineItems = [new LineItem { Description = "Widget", Quantity = 2, UnitPrice = 50m }], Subtotal = 100m, Total = 100m
        };
        Company.Quotes.Add(quote);

        var invoice = QuoteConversionService.Convert(quote, Company, new DateTime(2027, 3, 10))!;

        Assert.Equal((InvoiceStatus.Draft, IdGenerator.FormatInvoiceNumber(1)), (invoice.Status, invoice.InvoiceNumber));
        Assert.Null(invoice.Series);
        AssertUntouched(invoice);
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void AWriteOff_IsStillACreditNotePayment(string country)
    {
        var invoice = Sent(country);

        var payment = BadDebts.Create(Company, invoice, new DateTime(2027, 4, 1));

        Assert.True(payment.IsCreditNote);
        Assert.Equal(invoice.Id, payment.InvoiceId);
        Assert.Null(Company.CorrectionNotes);
        AssertUntouched(invoice);
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public async Task EmailingAnInvoice_SendsNoEInvoiceFile(string country)
    {
        UseNoExchangeRates();
        var invoice = Sent(country);
        var mail = new MailStub();
        using var service = new InvoiceEmailService(new ArgoEmailClient(new HttpClient(mail), () => ("LICENSE", "DEVICE")));

        var response = await service.SendInvoiceAsync(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), Company,
            new InvoiceEmailSettings { FromEmail = "billing@maple.test" });

        Assert.True(response.Success, response.Message);
        using var body = JsonDocument.Parse(Assert.Single(mail.Bodies));
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("xmlAttachment").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("pdfAttachment").ValueKind);
        Assert.DoesNotContain("data-einvoice", body.RootElement.GetProperty("html").GetString());
        Assert.Null(Core.EInvoicing.German.GermanEInvoices.EmailFiles(Company, invoice));
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void TheCustomerAndProductWindows_ShowNoEInvoicingRows(string country)
    {
        Company.Settings.Company.Country = country;

        var customers = new CustomerModalsViewModel();
        customers.OpenAddModal();
        var products = new ProductModalsViewModel();
        products.OpenAddModal();
        products.ModalUnitOfMeasure = "Bale";

        Assert.False(customers.EInvoicingFields.IsShown);
        Assert.False(products.ShowUnitCode);
        Assert.False(new InvoiceModalsViewModel().ShowsCroatianNotice);
        Assert.Null(EInvoiceCountries.Of(Company));
        Assert.False(EInvoiceAttention.Shows(Company));
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void TheOutbox_HasNothingToDo(string country)
    {
        Sent(country);

        Assert.False(Core.EInvoicing.Outbox.EInvoiceOutboxService.HasWork(Company));
        Assert.False(Core.EInvoicing.Incoming.IncomingEInvoices.Shows(Company));
        Assert.All(_modules, m => Assert.Empty(m.Written));
    }

    private void AssertUntouched(Invoice invoice)
    {
        Assert.Null(invoice.EInvoice);
        Assert.Null(invoice.EInvoiceDetails);
        Assert.Null(Company.EInvoiceOutbox);
        Assert.Null(Company.IncomingEInvoices);
        Assert.Null(Company.CorrectionNotes);
        Assert.Null(DocumentNumbering.ForEInvoicing(Company));
        Assert.Null(EInvoiceIssuer.PeekNumber(Company, invoice, invoice.IssueDate));
        Assert.All(_modules, m => Assert.Empty(m.Written));
    }

    private InvoiceModalsViewModel NewInvoice(string country)
    {
        Company.Settings.Company.Country = country;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Maple Leaf Supplies", Email = "billing@maple.test" });
        Company.Products.Add(new Product { Id = "PRD-1", Name = "Widget", Type = CategoryType.Revenue, UnitPrice = 100m });
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        vm.LineItems[0].SelectedProduct = vm.ProductOptions.First(p => p.Id == "PRD-1");
        vm.LineItems[0].Quantity = 1;
        vm.LineItems[0].UnitPrice = 100m;
        return vm;
    }

    private Invoice Sent(string country)
    {
        Company.Settings.Company.Country = country;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Maple Leaf Supplies", Email = "billing@maple.test" });
        var ids = new IdGenerator(Company);
        var invoice = new Invoice
        {
            Id = ids.NextInvoiceId(issueDate: new DateTime(2027, 3, 10)),
            InvoiceNumber = ids.NextInvoiceNumber(),
            CustomerId = "CUS-1",
            IssueDate = new DateTime(2027, 3, 10),
            DueDate = new DateTime(2027, 4, 9),
            Status = InvoiceStatus.Sent,
            OriginalCurrency = "USD",
            Subtotal = 100m,
            Total = 100m,
            Balance = 100m,
            LineItems = [new LineItem { Description = "Widget", Quantity = 1, UnitPrice = 100m }]
        };
        Company.Invoices.Add(invoice);
        return invoice;
    }

    /// <summary>Answers every portal publish as published and keeps each request's body.</summary>
    private sealed class PortalStub : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"success":true,"message":"Invoice published","emailSent":true}""") };
        }
    }

    /// <summary>Answers every email as sent and keeps each request's body.</summary>
    private sealed class MailStub : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":true,"message":"Email sent successfully."}""", Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private static IDisposable UsePortal(PortalStub stub)
    {
        var service = new PaymentPortalService();
        typeof(PaymentPortalService).GetField("_httpClient", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(service, new HttpClient(stub));

        var portal = typeof(App).GetProperty(nameof(App.PaymentPortalService), BindingFlags.Public | BindingFlags.Static)!;
        var priorPortal = portal.GetValue(null);
        portal.SetValue(null, service);

        var hadKey = PortalSettings.IsConfigured;
        var priorKey = PortalSettings.ApiKey;
        PortalSettings.SetActiveApiKey("test-key");

        return new Restore(() =>
        {
            portal.SetValue(null, priorPortal);
            if (hadKey)
                PortalSettings.SetActiveApiKey(priorKey);
            else
                PortalSettings.DeactivateApiKey();
            service.Dispose();
        });
    }
}
