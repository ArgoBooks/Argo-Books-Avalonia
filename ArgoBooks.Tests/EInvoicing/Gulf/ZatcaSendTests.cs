using System.Net;
using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Gulf;

/// <summary>A Saudi tax invoice sent from the invoice window: never shared once ZATCA rejects it, and kept in the chain whatever the portal does.</summary>
public sealed class ZatcaSendTests : ModalViewModelTestBase, IDisposable
{
    private static readonly PropertyInfo DialogProperty = typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private readonly EInvoicingScope _scope = new();
    private readonly ChainModule _module = new();
    private readonly object? _priorDialog = DialogProperty.GetValue(null);
    private readonly (TimeSpan Clearance, TimeSpan Try, TimeSpan Pause) _priorWaits =
        (InvoiceModalsViewModel.ZatcaClearanceWait, InvoiceModalsViewModel.ZatcaTryWait, InvoiceModalsViewModel.ZatcaTryPause);

    public ZatcaSendTests()
    {
        _scope.Use(EInvoiceCountry.SaudiArabia, _module);
        DialogProperty.SetValue(null, null);
        InvoiceModalsViewModel.ZatcaClearanceWait = TimeSpan.Zero;
        InvoiceModalsViewModel.ZatcaTryWait = TimeSpan.FromSeconds(5);
        InvoiceModalsViewModel.ZatcaTryPause = TimeSpan.Zero;

        Company.Settings.Company.Country = "Saudi Arabia";
        (Company.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.SaudiArabia).Enabled = true;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Al Murooj Hospitality Co.", Email = "ap@almurooj.test" });
        Company.Products.Add(new Product { Id = "PRD-1", Name = "Oud Al Diriyah 100 ml", Type = CategoryType.Revenue, UnitPrice = 300m });
    }

    public new void Dispose()
    {
        (InvoiceModalsViewModel.ZatcaClearanceWait, InvoiceModalsViewModel.ZatcaTryWait, InvoiceModalsViewModel.ZatcaTryPause) = _priorWaits;
        DialogProperty.SetValue(null, _priorDialog);
        _scope.Dispose();
        base.Dispose();
    }

    [Fact]
    public async Task ARejectedTaxInvoice_IsNeverShared_KeepsItsPlaceInTheChain_AndWaitsAsADraftToFix()
    {
        _module.Route.OnSend = (_, _) => Task.FromResult(new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Rejected, Problems = [EInvoicingKit.Problem("BR-KSA-63")]
        });
        var portal = new PortalStub(HttpStatusCode.OK);
        using var _ = PortalStub.Use(portal);
        var vm = NewInvoice();

        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);

        Assert.Empty(portal.Bodies);
        var invoice = Assert.Single(Company.Invoices);
        Assert.Equal(InvoiceStatus.Draft, invoice.Status);
        Assert.Equal(EInvoiceStatus.Rejected, invoice.EInvoice!.Status);
        Assert.Same(invoice.EInvoice, Assert.Single(_module.Chained));
        Assert.True(EInvoiceLock.ReopensForEditing(invoice));
        Assert.Empty(Company.Revenues);
        Assert.False(vm.IsCreateEditModalOpen);
    }

    [Fact]
    public async Task ATaxInvoiceZatcaMayHave_KeepsItsNumber_AndTheChainMoves_WhenThePortalFails()
    {
        _module.Route.OnSend = (_, _) => Task.FromResult(EInvoiceRouteResult.Retry("ZATCA answered HTTP 503."));
        var portal = new PortalStub(HttpStatusCode.InternalServerError);
        using var _ = PortalStub.Use(portal);
        var vm = NewInvoice();

        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);

        Assert.Single(portal.Bodies);
        var invoice = Assert.Single(Company.Invoices);
        Assert.NotNull(invoice.Series);
        Assert.True(invoice.EInvoice!.Offline);
        Assert.Same(invoice.EInvoice, Assert.Single(_module.Chained));
        Assert.Single(Company.EInvoiceOutbox!);
        Assert.Contains("ZATCA", vm.SuccessMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnIssueThatReachedZatca_KeepsItsNumber_EvenWithoutAnAnswer()
    {
        _module.Route.OnSend = (_, _) => Task.FromResult(EInvoiceRouteResult.Retry("The connection was closed."));
        var invoice = EInvoicingKit.Invoice(Company);
        var issue = EInvoiceIssuer.Begin(Company, invoice)!;

        Assert.False(await issue.TryAnswerBeforePrintingAsync(TimeSpan.FromSeconds(5)));
        issue.Abandon();

        Assert.True(issue.KeepsNumber);
        Assert.NotNull(invoice.Series);
        Assert.NotNull(issue.Record);
    }

    private InvoiceModalsViewModel NewInvoice()
    {
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        vm.LineItems[0].SelectedProduct = vm.ProductOptions.First(p => p.Id == "PRD-1");
        vm.LineItems[0].Quantity = 1;
        vm.LineItems[0].UnitPrice = 300m;
        return vm;
    }

    /// <summary>A Saudi-like module: it needs ZATCA's answer before printing and keeps each record whose place in the chain is taken.</summary>
    private sealed class ChainModule() : FakeModule(EInvoiceCountry.SaudiArabia), IEInvoiceAnswersBeforePrinting, IEInvoiceAfterIssue
    {
        public List<EInvoiceRecord> Chained { get; } = [];

        public bool NeedsAnswerBeforePrinting(CompanyData data, Core.EInvoicing.Model.EInvoiceDocument document) => true;

        public void Issued(CompanyData data, Invoice invoice, Core.Models.Invoices.CorrectionNote? note, EInvoiceRecord record) => Chained.Add(record);
    }

    /// <summary>Answers every portal publish with one status and keeps each request's body.</summary>
    private sealed class PortalStub(HttpStatusCode status) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(status == HttpStatusCode.OK
                    ? """{"success":true,"message":"Invoice published","emailSent":true}"""
                    : """{"success":false,"message":"The portal is down."}""")
            };
        }

        public static IDisposable Use(PortalStub stub)
        {
            var service = new PaymentPortalService();
            typeof(PaymentPortalService).GetField("_httpClient", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(service, new HttpClient(stub));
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

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
