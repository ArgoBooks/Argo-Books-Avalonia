using System.Net;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Tests.Services.SalesTax;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>An invoice made on the phone comes out exactly as the invoice window makes the same invoice, in Canada and in a US state.</summary>
public class PhoneInvoiceWindowMatchTests : ModalViewModelTestBase
{
    private static readonly DateTime IssueDate = new(2026, 3, 10);
    private static readonly DateTime DueDate = new(2026, 4, 9);

    private sealed record Place(string Country, string Province, string RulesCountry, string Agency, string Currency, string CustomerProvince, string GoodsCode);

    private static Place PlaceNamed(string name) => name switch
    {
        "Ontario to Ontario" => new("Canada", "Ontario", "CA", "ca-cra", "CAD", "Ontario", "CA:hst-on"),
        "Quebec to Quebec" => new("Canada", "Quebec", "CA", "ca-rq", "CAD", "Quebec", "CA:gst-qst"),
        "Ontario to British Columbia" => new("Canada", "Ontario", "CA", "ca-cra", "CAD", "British Columbia", "CA:gst"),
        "Texas to Texas" => new("United States", "Texas", "US", "us-tx", "USD", "Texas", "US:tx"),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
    };

    private static void Fill(CompanyData data, Place place)
    {
        data.Settings.Company.Name = "Northwind Trading";
        data.Settings.Company.Country = place.Country;
        data.Settings.Company.ProvinceState = place.Province;
        data.Settings.Localization.Currency = place.Currency;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = place.RulesCountry, AgencyId = place.Agency, IsHome = true, Frequency = SalesTaxFrequency.Quarterly
        });
        data.Customers.Add(new Customer
        {
            Id = "CUS-1", Name = "Acme", Email = "billing@acme.test",
            Address = new Address { Country = place.Country, State = place.CustomerProvince }
        });
        data.Products.Add(new Product { Id = "PRD-1", Name = "Widget", Type = CategoryType.Revenue, UnitPrice = 50m });
        data.Products.Add(new Product { Id = "PRD-2", Name = "Setup", Type = CategoryType.Revenue, ItemType = "Service", UnitPrice = 20m });
    }

    /// <summary>Fills the window as a user does: dates, then the lines, then the customer, which chooses every line's code again.</summary>
    private static InvoiceModalsViewModel FillWindow(SalesTaxRulesService rules, bool customLine)
    {
        var vm = new InvoiceModalsViewModel(rules);
        vm.OpenCreateModal();
        vm.ModalIssueDate = new DateTimeOffset(IssueDate, TimeSpan.Zero);
        vm.ModalDueDate = new DateTimeOffset(DueDate, TimeSpan.Zero);
        vm.SelectProductForLine(0, "PRD-1");
        vm.LineItems[0].Quantity = 2;
        vm.LineItems[0].UnitPrice = 50m;
        vm.AddLineItemCommand.Execute(null);
        if (customLine)
            vm.LineItems[1].Description = "Delivery";
        else
            vm.SelectProductForLine(1, "PRD-2");
        vm.LineItems[1].Quantity = 1;
        vm.LineItems[1].UnitPrice = 20m;
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        return vm;
    }

    private static InvoiceCreateData PhonePayload(bool send, bool customLine) => new()
    {
        CustomerId = "CUS-1",
        IssueDate = DateOnly.FromDateTime(IssueDate),
        DueDate = DateOnly.FromDateTime(DueDate),
        Lines =
        [
            new PhoneLine { ProductId = "PRD-1", Quantity = 2, UnitPrice = 50m },
            customLine
                ? new PhoneLine { Description = "Delivery", Quantity = 1, UnitPrice = 20m }
                : new PhoneLine { ProductId = "PRD-2", Quantity = 1, UnitPrice = 20m }
        ],
        Send = send
    };

    [Theory]
    [InlineData("Ontario to Ontario")]
    [InlineData("Quebec to Quebec")]
    [InlineData("Ontario to British Columbia")]
    [InlineData("Texas to Texas")]
    public async Task ADraft_IsTheDraftTheWindowSaves(string placeName)
    {
        UseNoExchangeRates();
        var place = PlaceNamed(placeName);
        var rules = SalesTaxTestRules.Service(place.RulesCountry);
        Fill(Company, place);
        var phone = new CompanyData();
        Fill(phone, place);

        await FillWindow(rules, customLine: true).SaveAsDraftCommand.ExecuteAsync(null);
        var result = new PhoneInvoiceHandler(() => new InvoiceSendService(null, null), rules)
            .Create(phone, PhoneInvoiceOps.Create("op-1"), PhonePayload(send: false, customLine: true));

        Assert.Equal(PhoneOpStatus.Booked, result.Status);
        var fromPhone = Assert.Single(phone.Invoices);
        Assert.Equal(InvoiceStatus.Draft, fromPhone.Status);
        Assert.Equal(place.GoodsCode, fromPhone.LineItems[0].TaxCodeId);
        Assert.True(fromPhone.TaxAmount > 0);
        Assert.Equal("op-1", fromPhone.PhoneUid);
        SameInvoice(Assert.Single(Company.Invoices), fromPhone);
        SameQueue(Company, phone);
    }

    [Theory]
    [InlineData("Ontario to Ontario")]
    [InlineData("Quebec to Quebec")]
    [InlineData("Ontario to British Columbia")]
    [InlineData("Texas to Texas")]
    public async Task ASentInvoice_IsTheInvoiceTheWindowSends(string placeName)
    {
        UseNoExchangeRates();
        var place = PlaceNamed(placeName);
        var rules = SalesTaxTestRules.Service(place.RulesCountry);
        Fill(Company, place);
        var phone = new CompanyData();
        Fill(phone, place);
        var portal = new PortalStub();
        using var _ = UsePortal(portal);

        var vm = FillWindow(rules, customLine: false);
        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasSendError, vm.SendErrorMessage);
        var handler = new PhoneInvoiceHandler(() => new InvoiceSendService(App.PaymentPortalService, null), rules);
        var created = handler.Create(phone, PhoneInvoiceOps.Create("op-1"), PhonePayload(send: true, customLine: false));
        var sent = await handler.SendAsync(phone, created.RecordId!, null, null, reminder: false, CancellationToken.None);

        Assert.Equal((PhoneOpStatus.Booked, (string?)null), (sent.Status, sent.Code));
        var fromPhone = Assert.Single(phone.Invoices);
        Assert.Equal(InvoiceStatus.Sent, fromPhone.Status);
        Assert.Equal(place.GoodsCode, fromPhone.LineItems[0].TaxCodeId);
        Assert.True(fromPhone.TaxAmount > 0);
        Assert.Equal(2, portal.Bodies.Count);
        SameJson(portal.Bodies[0], portal.Bodies[1]);
        SameInvoice(Assert.Single(Company.Invoices), fromPhone);
        SameRecord(Assert.Single(Company.Revenues), Assert.Single(phone.Revenues));
        SameQueue(Company, phone);
    }

    private static void SameInvoice(Invoice fromWindow, Invoice fromPhone)
    {
        fromPhone.PhoneUid = null;
        foreach (var entry in fromWindow.History.Concat(fromPhone.History))
            entry.Timestamp = default;
        SameRecord(fromWindow, fromPhone);
    }

    private static void SameRecord<T>(T fromWindow, T fromPhone) where T : class
    {
        SameJson(Unstamped(fromWindow), Unstamped(fromPhone));
    }

    // When each record was made is the one thing the two ways may differ in.
    private static string Unstamped<T>(T record)
    {
        var json = JsonSerializer.SerializeToNode(record)!.AsObject();
        json.Remove("createdAt");
        json.Remove("updatedAt");
        return json.ToJsonString();
    }

    private static void SameJson(string fromWindow, string fromPhone)
    {
        using var window = JsonDocument.Parse(fromWindow);
        using var phone = JsonDocument.Parse(fromPhone);
        var expected = window.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText());
        var actual = phone.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText());
        Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
        foreach (var (name, value) in expected)
            Assert.True(value == actual[name], $"{name}: the window has {value} and the phone has {actual[name]}");
    }

    private static void SameQueue(CompanyData window, CompanyData phone)
    {
        static IEnumerable<(string, string, string, DateTime, decimal, decimal, decimal)> Queued(CompanyData data) =>
            data.PendingConversions.Select(c => (c.TransactionId, c.TransactionType, c.OriginalCurrency, c.TransactionDate, c.Total, c.TaxAmount, c.Balance));

        Assert.Equal(Queued(window), Queued(phone));
    }

    /// <summary>Answers every publish as published and emailed, keeping each request's body.</summary>
    private sealed class PortalStub : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":true,"message":"Invoice published","emailSent":true}""")
            };
        }
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private static IDisposable UsePortal(PortalStub stub)
    {
        var service = new PaymentPortalService(new HttpClient(stub));
        var priorPortal = App.PaymentPortalService;
        App.SetPaymentPortalServiceForTesting(service);
        var hadKey = PortalSettings.IsConfigured;
        var priorKey = PortalSettings.ApiKey;
        PortalSettings.SetActiveApiKey("test-key");

        return new Restore(() =>
        {
            App.SetPaymentPortalServiceForTesting(priorPortal);
            if (hadKey)
                PortalSettings.SetActiveApiKey(priorKey);
            else
                PortalSettings.DeactivateApiKey();
            service.Dispose();
        });
    }
}
