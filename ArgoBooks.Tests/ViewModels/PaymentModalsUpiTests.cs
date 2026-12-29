using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>S13: Café Mocha pays INV/26-27/0438 by UPI on 4 January, and the payment keeps the UTR from the bank's message.</summary>
public class PaymentModalsUpiTests : ModalViewModelTestBase
{
    private const string Utr = "436812045781";

    private Invoice AddInvoice()
    {
        Company.Settings.Company.Country = "India";
        Company.Settings.Localization.Currency = "INR";
        var invoice = new Invoice
        {
            Id = "INV/26-27/0438", InvoiceNumber = "INV/26-27/0438", CustomerId = "CUS-CAFE", OriginalCurrency = "INR",
            Subtotal = 42_480m, Total = 42_480m, TotalUSD = 500m, Balance = 42_480m, Status = InvoiceStatus.Sent,
            IssueDate = new DateTime(2026, 12, 21), DueDate = new DateTime(2027, 1, 5)
        };
        Company.Invoices.Add(invoice);
        return invoice;
    }

    private PaymentModalsViewModel OpenUpiPayment(string reference)
    {
        var invoice = AddInvoice();
        var vm = new PaymentModalsViewModel();
        vm.OpenAddModalForInvoice(invoice.Id);
        vm.ModalAmount = "42480";
        vm.ModalDate = new DateTimeOffset(new DateTime(2027, 1, 4));
        vm.ModalPaymentMethod = "UPI";
        vm.ModalReferenceNumber = reference;
        return vm;
    }

    [Fact]
    public void AnIndianCompanysPaymentsOfferUpi()
    {
        AddInvoice();
        var vm = new PaymentModalsViewModel();

        vm.OpenAddModal();

        Assert.Contains("UPI", vm.ModalPaymentMethodOptions);
    }

    [Fact]
    public void OtherCompaniesPaymentsDoNot()
    {
        var vm = new PaymentModalsViewModel();

        vm.OpenAddModal();

        Assert.DoesNotContain("UPI", vm.ModalPaymentMethodOptions);
    }

    [Fact]
    public void ChoosingUpiAsksForTheUpiReference()
    {
        var vm = OpenUpiPayment("");

        Assert.True(vm.IsUpiPayment);
        vm.ModalPaymentMethod = "Cash";
        Assert.False(vm.IsUpiPayment);
    }

    [Fact]
    public async Task TheUtrIsKeptWithThePayment()
    {
        var vm = OpenUpiPayment("4368 1204 5781");

        await vm.SaveNewPayment();

        var payment = Assert.Single(Company.Payments);
        Assert.Equal(PaymentMethod.Upi, payment.PaymentMethod);
        Assert.Equal(Utr, payment.ReferenceNumber);
    }

    [Fact]
    public async Task AReferenceThatIsNoUtrIsSentBack()
    {
        var vm = OpenUpiPayment("43681204578");

        await vm.SaveNewPayment();

        Assert.Empty(Company.Payments);
        Assert.Equal("A UPI reference is the 12-digit UTR in your bank's payment message.", vm.ModalReferenceError);
    }

    [Fact]
    public async Task TheReferenceCanBeLeftEmpty()
    {
        var vm = OpenUpiPayment("");

        await vm.SaveNewPayment();

        var payment = Assert.Single(Company.Payments);
        Assert.Equal(PaymentMethod.Upi, payment.PaymentMethod);
        Assert.Null(payment.ReferenceNumber);
    }
}
