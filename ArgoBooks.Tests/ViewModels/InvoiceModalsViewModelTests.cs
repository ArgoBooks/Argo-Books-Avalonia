using System.Net;
using System.Reflection;
using System.Text.Json;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Drives the real InvoiceModalsViewModel against an in-memory company. Guards the invoice-paper
/// editing flows where a per-invoice tweak must NOT leak into shared, persisted state: editing the
/// logo on the paper must not mutate the shared template, and a recurring schedule must inherit the
/// invoice's actual payment terms rather than a hardcoded default.
/// </summary>
public class InvoiceModalsViewModelTests : ModalViewModelTestBase
{
    // A new company has no invoice templates until the form first opens, and adding the built-in ones is not an edit.
    [Fact]
    public void OpeningTheCreateForm_InANewCompany_LeavesItSaved()
    {
        var vm = new InvoiceModalsViewModel();

        vm.OpenCreateModal();

        Assert.NotEmpty(Company.InvoiceTemplates);
        Assert.False(Company.ChangesMade);
    }

    [Fact]
    public void SetLogoFromPaper_AppliesTheLogoToEveryTemplate()
    {
        // The invoice logo is a single company-wide choice, so setting it on the paper (while one
        // template is selected) must land on every template, not just the selected one.
        Company.InvoiceTemplates.Add(new InvoiceTemplate { Id = "tmpl-a", Name = "AAA a", ShowLogo = false });
        Company.InvoiceTemplates.Add(new InvoiceTemplate { Id = "tmpl-b", Name = "AAB b", ShowLogo = false });
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.SelectedTemplate = vm.TemplateOptions.First(t => t.Id == "tmpl-a");

        vm.SetLogoFromPaper("LOGO-DATA");

        Assert.All(Company.InvoiceTemplates, t =>
        {
            Assert.Equal("LOGO-DATA", t.LogoBase64);
            Assert.True(t.ShowLogo);
        });
    }

    [Fact]
    public void DeleteLogoFromPaper_RemovesTheLogoFromEveryTemplate()
    {
        Company.InvoiceTemplates.Add(new InvoiceTemplate { Id = "tmpl-a", Name = "AAA a", LogoBase64 = "LOGO", ShowLogo = true });
        Company.InvoiceTemplates.Add(new InvoiceTemplate { Id = "tmpl-b", Name = "AAB b", LogoBase64 = "LOGO", ShowLogo = true });
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.SelectedTemplate = vm.TemplateOptions.First(t => t.Id == "tmpl-a");

        vm.DeleteLogoFromPaper();

        Assert.All(Company.InvoiceTemplates, t =>
        {
            Assert.Null(t.LogoBase64);
            Assert.False(t.ShowLogo);
        });
    }

    [Fact]
    public async Task CreateAndSendInvoice_LineItemWithoutAProduct_ShowsAProductError()
    {
        // The customer deliberately has no email, so the send path stops at the email check before the product check is reached.
        Company.Customers.Add(new Customer { Id = "CUST-1", Name = "Acme" });
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUST-1");
        // A line with amounts (so the total is positive) but no product selected.
        vm.LineItems[0].Quantity = 1;
        vm.LineItems[0].UnitPrice = 100;

        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);

        Assert.True(vm.HasSendError);
        Assert.Contains("product", vm.SendErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SaveAsDraft_RecurringInvoice_DerivesPaymentTermsFromTheInvoiceDueDate()
    {
        Company.Customers.Add(new Customer { Id = "CUST-1", Name = "Acme" });
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUST-1");
        // Issue Jan 1, due Jan 16 -> a 15-day term.
        vm.ModalIssueDate = new DateTimeOffset(new DateTime(2026, 1, 1), TimeSpan.Zero);
        vm.ModalDueDate = new DateTimeOffset(new DateTime(2026, 1, 16), TimeSpan.Zero);
        vm.IsRecurring = true;
        vm.RecurringFrequency = Frequency.Monthly;
        vm.RecurringStartDate = new DateTimeOffset(new DateTime(2026, 1, 1), TimeSpan.Zero);

        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        var schedule = Assert.Single(Company.RecurringInvoices);
        Assert.Equal("Net 15", schedule.PaymentTerms);
    }

    /// <summary>
    /// The invoice being saved stands in for every occurrence up to its own issue date, and the
    /// schedule picks up with the first one after it. A start after the issue date is itself the
    /// next invoice; one before it must not produce a draft beside the invoice just saved.
    /// </summary>
    [Theory]
    [InlineData(10, 1, 10, 1)]
    [InlineData(8, 1, 10, 1)]
    [InlineData(9, 10, 10, 10)]
    public async Task SaveAsDraft_RecurringInvoice_NextInvoiceIsTheFirstOccurrenceAfterTheSavedOne(
        int startMonth, int startDay, int nextMonth, int nextDay)
    {
        Company.Customers.Add(new Customer { Id = "CUST-1", Name = "Acme" });
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUST-1");
        vm.ModalIssueDate = new DateTimeOffset(new DateTime(2026, 9, 10), TimeSpan.Zero);
        vm.ModalDueDate = new DateTimeOffset(new DateTime(2026, 10, 10), TimeSpan.Zero);
        vm.IsRecurring = true;
        vm.RecurringFrequency = Frequency.Monthly;
        vm.RecurringStartDate = new DateTimeOffset(new DateTime(2026, startMonth, startDay), TimeSpan.Zero);

        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        var schedule = Assert.Single(Company.RecurringInvoices);
        Assert.Equal(new DateTime(2026, nextMonth, nextDay), schedule.NextInvoiceDate);
    }

    /// <summary>
    /// Answers the portal's publish calls with the replies a test queues, and keeps the invoice id
    /// each call carried.
    /// </summary>
    private sealed class PortalStub : HttpMessageHandler
    {
        public Queue<Func<HttpResponseMessage>> Replies { get; } = new();
        public List<string> PublishedInvoiceIds { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var json = JsonDocument.Parse(body);
            PublishedInvoiceIds.Add(json.RootElement.GetProperty("invoiceId").GetString()!);
            return Replies.Dequeue()();
        }
    }

    private static HttpResponseMessage Published() => new(HttpStatusCode.OK)
    {
        Content = new StringContent("""{"success":true,"message":"Invoice published"}""")
    };

    private static HttpResponseMessage Rejected() => new(HttpStatusCode.BadRequest)
    {
        Content = new StringContent("""{"success":false,"message":"Missing required fields: customerName","errorCode":"MISSING_FIELDS"}""")
    };

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    /// <summary>Sends through a portal that answers from <paramref name="stub"/>.</summary>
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

    private InvoiceModalsViewModel NewInvoiceToSend()
    {
        Company.Customers.Add(new Customer { Id = "CUST-1", Name = "Acme", Email = "billing@acme.test" });
        Company.Products.Add(new Product { Id = "PRD-1", Name = "Widget", Type = CategoryType.Revenue, UnitPrice = 100m });
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUST-1");
        vm.LineItems[0].SelectedProduct = vm.ProductOptions.First(p => p.Id == "PRD-1");
        vm.LineItems[0].Quantity = 1;
        vm.LineItems[0].UnitPrice = 100m;
        return vm;
    }

    /// <summary>
    /// A send the portal turns down leaves nothing behind, so its number goes back for the next
    /// invoice. Keeping it left a permanent gap in the sequence.
    /// </summary>
    [Fact]
    public async Task CreateAndSendInvoice_PortalTurnsItDown_GivesTheNumberBack()
    {
        var portal = new PortalStub();
        using var _ = UsePortal(portal);
        var vm = NewInvoiceToSend();
        portal.Replies.Enqueue(Rejected);

        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);

        Assert.True(vm.HasSendError);
        Assert.Empty(Company.Invoices);
        Assert.Equal(0, Company.IdCounters.Invoice);
    }

    /// <summary>
    /// A send that times out may still have reached the portal, which then published and emailed the
    /// invoice under its id. Sending again under a new number gave the customer two invoices to pay,
    /// and a payment on the first had no invoice to land on. The retry keeps the number, so the portal
    /// updates the invoice it already holds.
    /// </summary>
    [Fact]
    public async Task CreateAndSendInvoice_TimedOut_RetryKeepsTheSameNumber()
    {
        var portal = new PortalStub();
        using var _ = UsePortal(portal);
        var vm = NewInvoiceToSend();
        portal.Replies.Enqueue(() => throw new TaskCanceledException());
        portal.Replies.Enqueue(Published);

        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);
        Assert.True(vm.HasSendError);
        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);

        var invoice = Assert.Single(Company.Invoices);
        Assert.Equal(2, portal.PublishedInvoiceIds.Count);
        Assert.Equal(portal.PublishedInvoiceIds[0], portal.PublishedInvoiceIds[1]);
        Assert.Equal(portal.PublishedInvoiceIds[0], invoice.Id);
        Assert.Equal(1, Company.IdCounters.Invoice);
    }

    /// <summary>
    /// Sending a continued draft wrote the form into the draft before publishing, so a failed send
    /// left the draft holding edits the user then chose to discard.
    /// </summary>
    [Fact]
    public async Task CreateAndSendInvoice_ContinuedDraftFailsToSend_LeavesTheDraftAsItWas()
    {
        var portal = new PortalStub();
        using var _ = UsePortal(portal);
        Company.Customers.Add(new Customer { Id = "CUST-2", Name = "Beta", Email = "billing@beta.test" });
        var vm = NewInvoiceToSend();
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        var draft = Assert.Single(Company.Invoices);
        var total = draft.Total;

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = draft.Id });
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUST-2");
        vm.LineItems[0].UnitPrice = 250m;
        portal.Replies.Enqueue(Rejected);
        await vm.CreateAndSendInvoiceCommand.ExecuteAsync(null);

        Assert.True(vm.HasSendError);
        Assert.Equal("CUST-1", draft.CustomerId);
        Assert.Equal(total, draft.Total);
        Assert.Equal(100m, Assert.Single(draft.LineItems).UnitPrice);
        Assert.Equal(InvoiceStatus.Draft, draft.Status);
    }

    // A return's refund is undone through its return, so the invoice history offers no edit or delete for it.
    [Fact]
    public void History_OffersNoEditForARefundRecordedByAReturn()
    {
        Company.Invoices.Add(new ArgoBooks.Core.Models.Transactions.Invoice { Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1" });
        Company.Payments.Add(new ArgoBooks.Core.Models.Transactions.Payment { Id = "PAY-1", InvoiceId = "INV-1", Amount = 100m, Date = new DateTime(2026, 1, 5) });
        Company.Payments.Add(new ArgoBooks.Core.Models.Transactions.Payment { Id = "PAY-2", InvoiceId = "INV-1", Amount = -40m, Date = new DateTime(2026, 1, 9) });
        Company.Returns.Add(new ArgoBooks.Core.Models.Tracking.Return { Id = "RET-1", ReturnType = "Customer", OriginalTransactionId = "REV-1", RefundRecordId = "PAY-2" });
        var vm = new InvoiceModalsViewModel();

        vm.OpenHistoryModal(new InvoiceDisplayItem { Id = "INV-1" });

        Assert.True(vm.HistoryItems.Single(h => h.PaymentId == "PAY-1").CanEditPayment);
        Assert.False(vm.HistoryItems.Single(h => h.PaymentId == "PAY-2").CanEditPayment);
    }

    // A write-off is removed by deleting it, never edited.
    [Fact]
    public void History_WriteOffRow_CanBeDeletedNotEdited()
    {
        Company.Invoices.Add(new ArgoBooks.Core.Models.Transactions.Invoice { Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1" });
        Company.Payments.Add(new ArgoBooks.Core.Models.Transactions.Payment
        {
            Id = "PAY-1", InvoiceId = "INV-1", Amount = -60m, Date = new DateTime(2026, 1, 9),
            IsRefund = true, IsCreditNote = true, IsBadDebt = true
        });
        var vm = new InvoiceModalsViewModel();

        vm.OpenHistoryModal(new InvoiceDisplayItem { Id = "INV-1" });

        var row = vm.HistoryItems.Single(h => h.PaymentId == "PAY-1");
        Assert.False(row.CanEditPayment);
        Assert.True(row.CanDeletePayment);
        Assert.StartsWith("Written off", row.Description);
    }

    [Fact]
    public void DueThisWeek_LeavesOutWrittenOffInvoices()
    {
        var due = DateTime.Today.AddDays(3);
        Company.Invoices.Add(new ArgoBooks.Core.Models.Transactions.Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1", Status = InvoiceStatus.Sent,
            IssueDate = DateTime.Today, DueDate = due, Total = 100m, Balance = 100m
        });
        Company.Invoices.Add(new ArgoBooks.Core.Models.Transactions.Invoice
        {
            Id = "INV-2", InvoiceNumber = "INV-2", CustomerId = "CUS-1", Status = InvoiceStatus.WrittenOff,
            IssueDate = DateTime.Today, DueDate = due, Total = 100m, AmountWrittenOff = 100m
        });

        var vm = new InvoicesPageViewModel();

        Assert.Equal(1, vm.DueThisWeekCount);
    }

    [Fact]
    public void WriteOffMessage_MentionsTaxOnlyWhenThereIsTax()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        Company.Invoices.Add(new ArgoBooks.Core.Models.Transactions.Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1", Status = InvoiceStatus.Sent,
            Subtotal = 100m, TaxAmount = 10m, Total = 110m, Balance = 110m
        });
        Company.Invoices.Add(new ArgoBooks.Core.Models.Transactions.Invoice
        {
            Id = "INV-2", InvoiceNumber = "INV-2", CustomerId = "CUS-1", Status = InvoiceStatus.Sent,
            Subtotal = 100m, TaxAmount = 0m, Total = 100m, Balance = 100m
        });
        var vm = new InvoiceModalsViewModel();

        vm.OpenWriteOffModal(new InvoiceDisplayItem { Id = "INV-1" }, null);
        Assert.Contains("sales tax", vm.WriteOffMessage);

        vm.OpenWriteOffModal(new InvoiceDisplayItem { Id = "INV-2" }, null);
        Assert.DoesNotContain("sales tax", vm.WriteOffMessage);
    }

    private InvoiceModalsViewModel OntarioEditor()
    {
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "ON";
        Company.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true, Frequency = SalesTaxFrequency.Quarterly
        });
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme", Address = new ArgoBooks.Core.Models.Common.Address { Country = "Canada", State = "ON" } });
        var vm = new InvoiceModalsViewModel(ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA"));
        vm.OpenCreateModal();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        vm.LineItems[0].Quantity = 1;
        vm.LineItems[0].UnitPrice = 100m;
        return vm;
    }

    [Fact]
    public async Task SavingADraft_KeepsLineCodesAndParts_AndUndoPutsThemBack()
    {
        var vm = OntarioEditor();
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        var invoice = Assert.Single(Company.Invoices);
        Assert.Equal("CA:hst-on", Assert.Single(invoice.LineItems).TaxCodeId);
        Assert.Equal(13.00m, Assert.Single(invoice.TaxParts).Amount);

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = invoice.Id });
        vm.SelectTaxCodeForLine(0, "CA:zero");
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        Assert.Equal("CA:zero", Assert.Single(invoice.LineItems).TaxCodeId);
        Assert.Empty(invoice.TaxParts);
        Assert.Equal(0m, invoice.TaxAmount);

        Undo();

        Assert.Equal("CA:hst-on", Assert.Single(invoice.LineItems).TaxCodeId);
        Assert.Equal(13.00m, Assert.Single(invoice.TaxParts).Amount);
        Assert.Equal(113.00m, invoice.Total);
    }

    [Fact]
    public void ChangingALinesCode_DropsATypedTax()
    {
        var vm = OntarioEditor();
        vm.ApplyPaperEdit("taxAmountValue", null, "12.00");
        Assert.Equal(12.00m, vm.TaxAmount);

        vm.SelectTaxCodeForLine(0, "CA:gst");

        Assert.Equal(5.00m, vm.TaxAmount);
    }

    [Fact]
    public void PricesIncludingTax_WorksTheTaxOutFromInsideAndDoesNotAddIt()
    {
        var vm = OntarioEditor();
        vm.LineItems[0].UnitPrice = 113m;

        vm.PricesIncludeTax = true;

        Assert.Equal(13.00m, vm.TaxAmount);
        Assert.Equal(113.00m, vm.Total);
    }

    [Fact]
    public void AddingACodeFromALine_GivesThatLineTheNewCode()
    {
        var vm = OntarioEditor();

        vm.CreateTaxCodeForLine(0);
        Assert.True(vm.TaxPicker.IsFormOpen);
        vm.TaxPicker.FormName = "Tax at 9%";
        vm.TaxPicker.FormParts[0].Percent = "9";
        vm.TaxPicker.SaveCodeCommand.Execute(null);

        var code = Assert.Single(Company.TaxCodes);
        Assert.Equal(code.Id, vm.LineItems[0].TaxCodeId);
        Assert.Equal(9.00m, vm.TaxAmount);
        Assert.False(vm.TaxPicker.IsFormOpen);
    }

    /// <summary>A US code starts from the state's own agency, so two city rates in one state are two codes owed to it.</summary>
    [Fact]
    public void TwoTexasCityCodes_AreTwoCodesOwedToTexas()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Company.ProvinceState = "TX";
        Company.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "US", AgencyId = "us-tx", IsHome = true, Frequency = SalesTaxFrequency.Quarterly
        });
        var vm = new InvoiceModalsViewModel(ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service());
        vm.OpenCreateModal();

        foreach (var city in new[] { "Texas, Austin", "Texas, Dallas" })
        {
            vm.TaxPicker.OpenAddForm();
            Assert.Equal("us-tx", vm.TaxPicker.FormParts.Single().Agency?.Id);
            vm.TaxPicker.FormName = city;
            vm.TaxPicker.FormParts[0].Percent = "8.25";
            vm.TaxPicker.SaveCodeCommand.Execute(null);
        }

        Assert.Equal(new[] { "Texas, Austin 8.25%", "Texas, Dallas 8.25%" }, Company.TaxCodes.Select(c => c.Name));
        Assert.Equal(2, Company.TaxCodes.Select(c => c.Id).Distinct().Count());
        Assert.All(Company.TaxCodes, c =>
        {
            Assert.StartsWith("custom:", c.Id);
            Assert.Equal("US", c.Country);
            Assert.Equal("TX", c.Region);
            var part = Assert.Single(c.Parts);
            Assert.Equal("us-tx", part.AgencyId);
            Assert.Equal(8.25m, part.Percent);
            Assert.Equal(0m, part.ClaimableShare);
            Assert.False(string.IsNullOrEmpty(part.Id));
        });
    }
}
