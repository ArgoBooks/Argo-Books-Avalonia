using System.Globalization;
using System.Net;
using System.Text;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.SalesTax;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The India fields of the expense window (S10): the supplier's invoice number, and the reverse-charge card for December's shop rent.</summary>
public class IndiaExpenseTests : ModalViewModelTestBase
{
    private static readonly DateTime RentDate = new(2026, 12, 1);

    private void MakeIndian()
    {
        UseRupeeRate();
        Company.Settings.Company.Country = "India";
        Company.Settings.Company.ProvinceState = "MH";
        Company.Settings.Localization.Currency = "INR";
        Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "IN", AgencyId = DocumentNumbering.GstAgencyId, IsHome = true,
            Number = "27AKXPD4821M1Z6", FilingMethodId = "regular", YearStartMonth = 4, Frequency = SalesTaxFrequency.Monthly
        });
        var numbering = DocumentNumbering.For(Company)!;
        foreach (var date in new[] { RentDate, DateTime.Today })
        {
            numbering.SetNextNumber(IndiaDocumentKind.SelfInvoice, date, 10);
            numbering.SetNextNumber(IndiaDocumentKind.PaymentVoucher, date, 10);
        }
        Company.Suppliers.Add(new Supplier
        {
            Id = "SUP-RENT",
            Name = "Suresh Bhosale",
            Address = new Address { City = "Pune", State = "MH", Country = "India" },
            India = new SupplierIndia { GstStatus = GstStatus.Unregistered, ReverseCharge = ReverseChargeSupply.ShopRent, Pan = "ALQPB3306H" }
        });
        Company.Products.Add(new Product { Id = "P-RENT", Name = "Shop rent", CostPrice = 45_000m });
    }

    // Saving in rupees needs a rate to dollars, which a test serves itself rather than fetching.
    private void UseRupeeRate()
    {
        UseNoExchangeRates();
        typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance))!
            .SetValue(null, new ExchangeRateService(new ArgoBooks.Tests.Services.LicenseServiceTests.MockPlatformService(), new HttpClient(new RupeeRates())));
    }

    private sealed class RupeeRates : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "success": true, "base": "USD", "rates": { "INR": 85 } }""", Encoding.UTF8, "application/json")
            });
    }

    private ExpenseModalsViewModel RentForm(bool paid = true)
    {
        var vm = new ExpenseModalsViewModel(SalesTaxTestRules.Service("IN"));
        vm.OpenAddModal();
        vm.ModalDate = new DateTimeOffset(RentDate);
        vm.SelectedSupplier = vm.SupplierOptions.First(s => s.Id == "SUP-RENT");
        var line = vm.LineItems.First();
        line.SelectedProduct = vm.ProductOptions.First(p => p.Id == "P-RENT");
        line.Quantity = 1;
        line.UnitPrice = 45_000m;
        vm.ModalBillPaid = paid;
        return vm;
    }

    private static ExpenseDisplayItem Row(Expense expense) => new() { Id = expense.Id };

    private static string December => RentDate.ToString("MMMM", CultureInfo.CurrentCulture);

    [Fact(DisplayName = "S10: December's rent from the unregistered landlord shows the reverse-charge card with ₹4,050 CGST and ₹4,050 SGST")]
    public void RentFromTheLandlord_ShowsTheCard()
    {
        MakeIndian();
        var vm = RentForm();
        var india = vm.IndiaExpense;

        Assert.Equal("IN:reverse-charge-cgst-sgst", vm.ModalTaxCodeId);
        Assert.Equal(0m, vm.ModalTaxAmount);
        Assert.True(india.IsShown);
        Assert.True(india.ShowCard);
        Assert.Equal("You pay the GST on this purchase, not Suresh Bhosale.", india.Intro);
        Assert.Equal(
            new[]
            {
                new ReverseChargeRow("What they supply", "Rent of a shop or office · SAC 9972"),
                new ReverseChargeRow("Taxable value", "45,000.00"),
                new ReverseChargeRow("CGST 9%", "4,050.00"),
                new ReverseChargeRow("SGST 9%", "4,050.00")
            },
            india.Rows);
        Assert.Equal($"You pay this in cash with {December}'s GSTR-3B, and claim it back as credit in the same return.", india.PayNote);
        Assert.Equal("Self-invoice SI/26-27/0010 · Payment voucher PV/26-27/0010", india.Documents);
        Assert.True(india.CanViewSelfInvoice);
        Assert.True(india.CanViewPaymentVoucher);
    }

    [Fact(DisplayName = "S10: saving the rent gives it SI/26-27/0010 and PV/26-27/0010 and the supplier's invoice number, and undo and redo keep them")]
    public async Task SavingTheRent_IssuesItsDocuments()
    {
        MakeIndian();
        var vm = RentForm();
        vm.IndiaExpense.SupplierInvoiceNumber = "  R-12 ";

        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var rent = Assert.Single(Company.Expenses);
        Assert.Equal("R-12", rent.Gst?.SupplierInvoiceNumber);
        Assert.Equal("SI/26-27/0010", rent.Gst?.SelfInvoice?.Number);
        Assert.Equal("PV/26-27/0010", rent.Gst?.PaymentVoucher?.Number);

        Undo();
        Assert.Empty(Company.Expenses);
        Redo();
        Assert.Equal("SI/26-27/0010", Assert.Single(Company.Expenses).Gst?.SelfInvoice?.Number);
        Assert.Equal("SI/26-27/0011", DocumentNumbering.For(Company)!.Peek(IndiaDocumentKind.SelfInvoice, RentDate));
    }

    [Fact(DisplayName = "S10: editing saved rent shows its own numbers, and the next rent shows the next ones")]
    public async Task EditingSavedRent_ShowsItsOwnNumbers()
    {
        MakeIndian();
        var vm = RentForm();
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var rent = Company.Expenses.Single();

        vm.OpenEditModal(Row(rent));
        Assert.Equal("Self-invoice SI/26-27/0010 · Payment voucher PV/26-27/0010", vm.IndiaExpense.Documents);
        Assert.False(vm.HasEditModalChanges);

        var next = RentForm();
        Assert.Equal("Self-invoice SI/26-27/0011 · Payment voucher PV/26-27/0011", next.IndiaExpense.Documents);
    }

    [Fact(DisplayName = "Rule 52: an unpaid bill has only its self-invoice, and marking it paid adds the payment voucher, which undo takes away")]
    public async Task UnpaidBill_GetsItsVoucherWhenMarkedPaid()
    {
        MakeIndian();
        var vm = RentForm(paid: false);
        Assert.Equal("Self-invoice SI/26-27/0010 · Payment voucher when you pay", vm.IndiaExpense.Documents);
        Assert.False(vm.IndiaExpense.CanViewPaymentVoucher);

        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var rent = Assert.Single(Company.Expenses);
        Assert.Null(rent.Gst?.PaymentVoucher);

        vm.MarkBillPaid(Row(rent));
        var voucher = rent.Gst?.PaymentVoucher;
        Assert.NotNull(voucher);
        Assert.StartsWith("PV/", voucher.Number);
        Assert.Equal(DateTime.Today, voucher.Date);
        Assert.Equal("SI/26-27/0010", rent.Gst?.SelfInvoice?.Number);

        Undo();
        Assert.Null(rent.Gst?.PaymentVoucher);
        Assert.Equal("SI/26-27/0010", rent.Gst?.SelfInvoice?.Number);
        Redo();
        Assert.Equal(voucher.Number, rent.Gst?.PaymentVoucher?.Number);
    }

    [Fact(DisplayName = "Undoing new rent gives SI/26-27/0010 and PV/26-27/0010 back, so the next rent takes them")]
    public async Task UndoingNewRent_GivesItsNumbersBack()
    {
        MakeIndian();
        await RentForm().SaveTransactionCommand.ExecuteAsync(null);

        Undo();

        var numbering = DocumentNumbering.For(Company)!;
        Assert.Equal("SI/26-27/0010", numbering.Peek(IndiaDocumentKind.SelfInvoice, RentDate));
        Assert.Equal("PV/26-27/0010", numbering.Peek(IndiaDocumentKind.PaymentVoucher, RentDate));
        Redo();
        Assert.Equal("SI/26-27/0010", Assert.Single(Company.Expenses).Gst?.SelfInvoice?.Number);
        Assert.Equal("SI/26-27/0011", numbering.Peek(IndiaDocumentKind.SelfInvoice, RentDate));
    }

    [Fact(DisplayName = "Redoing rent whose self-invoice number another purchase has taken since is refused")]
    public async Task RedoingRent_WhoseNumberWasTakenSince_IsRefused()
    {
        MakeIndian();
        await RentForm().SaveTransactionCommand.ExecuteAsync(null);
        Undo();
        TakeNextNumber(IndiaDocumentKind.SelfInvoice, RentDate);

        Redo();

        Assert.Equal("EXP-TOOK", Assert.Single(Company.Expenses).Id);
    }

    [Fact(DisplayName = "Undoing an edit that paid the rent gives its new voucher number back, and a redo after another document took it is refused")]
    public async Task UndoingAnEditThatPaidTheRent_GivesTheVoucherNumberBack()
    {
        MakeIndian();
        var vm = RentForm(paid: false);
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var rent = Assert.Single(Company.Expenses);
        Assert.Null(rent.Gst?.PaymentVoucher);

        vm.OpenEditModal(Row(rent));
        vm.ModalBillPaid = true;
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var voucher = rent.Gst!.PaymentVoucher!.Number;

        Undo();

        Assert.Null(rent.Gst?.PaymentVoucher);
        Assert.Equal(voucher, DocumentNumbering.For(Company)!.Peek(IndiaDocumentKind.PaymentVoucher, DateTime.Today));
        TakeNextNumber(IndiaDocumentKind.PaymentVoucher, DateTime.Today);
        Redo();
        Assert.False(rent.IsPaid);
        Assert.Null(rent.Gst?.PaymentVoucher);
    }

    [Fact(DisplayName = "Undoing Mark as paid gives the payment voucher's number back, and a redo after another document took it is refused")]
    public async Task UndoingMarkPaid_GivesTheVoucherNumberBack()
    {
        MakeIndian();
        var vm = RentForm(paid: false);
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var rent = Assert.Single(Company.Expenses);
        vm.MarkBillPaid(Row(rent));
        var voucher = rent.Gst!.PaymentVoucher!.Number;

        Undo();

        Assert.Equal(voucher, DocumentNumbering.For(Company)!.Peek(IndiaDocumentKind.PaymentVoucher, DateTime.Today));
        TakeNextNumber(IndiaDocumentKind.PaymentVoucher, DateTime.Today);
        Redo();
        Assert.False(rent.IsPaid);
        Assert.Null(rent.Gst?.PaymentVoucher);
    }

    // Another purchase takes the number without an undo step of its own, as a recurring purchase does.
    private void TakeNextNumber(IndiaDocumentKind kind, DateTime date)
    {
        var claimed = DocumentNumbering.For(Company)!.Claim(kind, date);
        var document = new GstDocument { Number = claimed.Number, Series = claimed.Series, Date = date };
        Company.Expenses.Add(new Expense
        {
            Id = "EXP-TOOK", Date = date, PaidDate = date, SupplierId = "SUP-RENT", Amount = 1_000m, Total = 1_000m, OriginalCurrency = "INR",
            Gst = kind == IndiaDocumentKind.SelfInvoice ? new ExpenseGst { SelfInvoice = document } : new ExpenseGst { PaymentVoucher = document }
        });
    }

    [Fact(DisplayName = "S19: the supplier's invoice number typed on an edit is a change, is saved, and undo puts the old one back")]
    public async Task SupplierInvoiceNumber_IsSavedAndUndone()
    {
        MakeIndian();
        var vm = RentForm();
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var rent = Company.Expenses.Single();

        vm.OpenEditModal(Row(rent));
        Assert.Equal(string.Empty, vm.IndiaExpense.SupplierInvoiceNumber);
        vm.IndiaExpense.SupplierInvoiceNumber = "R-12";
        Assert.True(vm.HasEditModalChanges);
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Equal("R-12", rent.Gst?.SupplierInvoiceNumber);
        Assert.Equal("SI/26-27/0010", rent.Gst?.SelfInvoice?.Number);
        Undo();
        Assert.Null(rent.Gst?.SupplierInvoiceNumber);
        Assert.Equal("SI/26-27/0010", rent.Gst?.SelfInvoice?.Number);
        Redo();
        Assert.Equal("R-12", rent.Gst?.SupplierInvoiceNumber);
    }

    [Fact(DisplayName = "A company outside India sees neither field, and its expenses carry no GST details")]
    public async Task OutsideIndia_ShowsNothing()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Products.Add(new Product { Id = "P1", Name = "Rent", CostPrice = 500m });
        var vm = new ExpenseModalsViewModel();
        vm.OpenAddModal();
        var line = vm.LineItems.First();
        line.SelectedProduct = vm.ProductOptions.First(p => p.Id == "P1");
        line.Quantity = 1;
        line.UnitPrice = 500m;

        Assert.False(vm.IndiaExpense.IsShown);
        Assert.False(vm.IndiaExpense.ShowCard);
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        Assert.Null(Assert.Single(Company.Expenses).Gst);
    }

    [Fact(DisplayName = "The revenue window has no India expense fields")]
    public void RevenueWindow_HasNoIndiaFields()
    {
        ITransactionModalsViewModel revenue = new RevenueModalsViewModel();
        Assert.Null(revenue.IndiaExpense);
    }
}
