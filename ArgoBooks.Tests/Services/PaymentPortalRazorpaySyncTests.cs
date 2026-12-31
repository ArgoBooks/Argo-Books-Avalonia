using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>A customer who pays an invoice through Razorpay on the portal comes back from the sync as a Razorpay payment, and so does its refund.</summary>
public class PaymentPortalRazorpaySyncTests
{
    private static (CompanyData Company, Invoice Invoice) Seed()
    {
        var invoice = new Invoice
        {
            Id = "INV-001",
            InvoiceNumber = "INV-2026-001",
            CustomerId = "CUST-001",
            Total = 1180m,
            TotalUSD = 14.16m,
            OriginalCurrency = "INR",
            Status = InvoiceStatus.Sent,
        };
        var company = new CompanyData();
        company.Settings.Company.Country = "India";
        company.Invoices.Add(invoice);
        return (company, invoice);
    }

    private static PortalPaymentRecord RazorpayPayment() => new()
    {
        Id = 7,
        InvoiceId = "INV-001",
        CustomerName = "Asha Verma",
        Amount = 1180m,
        Currency = "INR",
        PaymentMethod = "razorpay",
        ProviderPaymentId = "pay_29QQoUBi66xm2f",
        ProviderTransactionId = "order_9A33XWu170gUtm",
        ReferenceNumber = "pay_29QQoUBi66xm2f",
        CreatedAt = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc),
    };

    [Fact]
    public void A_Razorpay_payment_is_recorded_as_an_online_Razorpay_payment()
    {
        var (company, invoice) = Seed();

        var result = PaymentPortalService.ProcessSyncedPayments([RazorpayPayment()], company);

        var payment = Assert.Single(result.NewPayments);
        Assert.Equal(PaymentMethod.Razorpay, payment.PaymentMethod);
        Assert.Equal(PaymentSource.Online, payment.Source);
        Assert.Equal("pay_29QQoUBi66xm2f", payment.ProviderPaymentId);
        Assert.Equal("INR", payment.OriginalCurrency);
        Assert.Equal(1180m, payment.Amount);
        Assert.Equal("Online payment via Razorpay", payment.Notes);
        Assert.Equal(1180m, invoice.AmountPaid);
    }

    [Fact]
    public void A_Razorpay_refund_links_back_to_the_payment_it_refunds()
    {
        var (company, _) = Seed();
        PaymentPortalService.ProcessSyncedPayments([RazorpayPayment()], company);
        var original = Assert.Single(company.Payments);

        PaymentPortalService.ProcessSyncedPayments(
        [
            new PortalPaymentRecord
            {
                Id = 8,
                InvoiceId = "INV-001",
                Amount = -500m,
                Currency = "INR",
                PaymentMethod = "razorpay",
                ProviderPaymentId = "rfnd_FP8QHiV938haTz",
                ReferenceNumber = "rfnd_FP8QHiV938haTz",
                IsRefund = true,
                RefundedProviderPaymentId = "pay_29QQoUBi66xm2f",
                CreatedAt = new DateTime(2026, 12, 31, 9, 0, 0, DateTimeKind.Utc),
            }
        ], company);

        var refund = Assert.Single(company.Payments, p => p.IsRefund);
        Assert.Equal(PaymentMethod.Razorpay, refund.PaymentMethod);
        Assert.Equal(original.Id, refund.RefundedFromPaymentId);
        Assert.Equal(-500m, refund.Amount);
        Assert.Equal("Refund issued via Razorpay", refund.Notes);
    }

    [Fact]
    public void A_Razorpay_payment_shows_as_Razorpay()
    {
        Assert.Equal("Razorpay", PaymentMethod.Razorpay.GetDisplayName());
    }
}
