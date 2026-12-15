using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Writing off what a customer still owes as bad debt (docs/Calculations.md §5, §6). Every amount is in USD.</summary>
public class BadDebtTests
{
    private static readonly DateTime SaleDate = new(2024, 3, 1);

    // One invoice of 100, no tax, with its sale, part paid.
    private static (CompanyData Data, Invoice Invoice, Revenue Sale) InvoicedSale(decimal paid)
    {
        var data = new CompanyData();
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1", IssueDate = SaleDate, DueDate = SaleDate.AddDays(30),
            OriginalCurrency = "USD", Total = 100m, TotalUSD = 100m, Balance = 100m, BalanceUSD = 100m, Status = InvoiceStatus.Sent
        };
        data.Invoices.Add(invoice);
        var sale = new Revenue
        {
            Id = "SAL-1", Date = SaleDate, OriginalCurrency = "USD", CustomerId = "CUS-1", InvoiceId = invoice.Id,
            Amount = 100m, Total = 100m, TotalUSD = 100m, PaymentStatus = RevenuePaymentStatus.Unpaid,
            LineItems = [new LineItem { Description = "Chair", Quantity = 10, UnitPrice = 10m }]
        };
        data.Revenues.Add(sale);
        if (paid > 0)
            Pay(data, invoice, paid, SaleDate.AddDays(1));
        return (data, invoice, sale);
    }

    private static void Pay(CompanyData data, Invoice invoice, decimal amount, DateTime date)
    {
        data.Payments.Add(new Payment
        {
            Id = $"PAY-{data.Payments.Count + 100}", InvoiceId = invoice.Id, CustomerId = "CUS-1", Date = date,
            Amount = amount, AmountUSD = amount, OriginalCurrency = "USD"
        });
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, data.Revenues);
    }

    private static Payment WriteOff(CompanyData data, Invoice invoice)
    {
        var writeOff = BadDebts.Create(data, invoice, new DateTime(2024, 6, 1));
        writeOff.AmountUSD = writeOff.Amount;
        data.Payments.Add(writeOff);
        BadDebts.Recalculate(data, invoice);
        return writeOff;
    }

    [Fact]
    public void WriteOff_UnpaidInvoice_ClearsBalance_StatusWrittenOff()
    {
        var (data, invoice, _) = InvoicedSale(paid: 0m);

        WriteOff(data, invoice);

        Assert.Equal(0m, invoice.Balance);
        Assert.Equal(100m, invoice.AmountWrittenOff);
        Assert.Equal(0m, invoice.AmountCredited);
        Assert.Equal(InvoiceStatus.WrittenOff, invoice.Status);
        Assert.False(invoice.IsOverdue);
    }

    [Fact]
    public void PartlyPaid_WritesOffTheRest_SaleStaysUncollected()
    {
        var (data, invoice, sale) = InvoicedSale(paid: 60m);

        var writeOff = WriteOff(data, invoice);

        Assert.Equal(-40m, writeOff.Amount);
        Assert.Equal(40m, invoice.AmountWrittenOff);
        Assert.Equal(InvoiceStatus.WrittenOff, invoice.Status);
        Assert.False(RevenueAggregator.IsCollected(sale));
    }

    [Theory]
    [InlineData(0, 100, InvoiceStatus.Sent)]
    [InlineData(60, 40, InvoiceStatus.Partial)]
    public void RemovingTheWriteOff_RestoresTheEarlierStatus(int paid, int balance, InvoiceStatus expected)
    {
        var (data, invoice, _) = InvoicedSale(paid);
        var writeOff = WriteOff(data, invoice);

        data.Payments.Remove(writeOff);
        BadDebts.Recalculate(data, invoice);

        Assert.Equal(expected, invoice.Status);
        Assert.Equal(balance, invoice.Balance);
    }

    [Fact]
    public void TaxPart_IsTheBalancesShareOfTax()
    {
        var data = new CompanyData();
        var invoice = new Invoice { Id = "INV-1", Total = 113m, TaxAmount = 13m, AmountPaid = 56.50m, Balance = 56.50m, OriginalCurrency = "USD" };
        Assert.Equal(6.50m, BadDebts.TaxPart(data, invoice));

        var untaxed = new Invoice { Id = "INV-2", Total = 100m, Balance = 40m, OriginalCurrency = "USD" };
        Assert.Equal(0m, BadDebts.TaxPart(data, untaxed));
    }

    // 100 + 13 tax + a 50 deposit, unpaid: the deposit was never revenue, so it is neither bad debt nor taxed.
    [Fact]
    public void UnpaidDeposit_IsNotBadDebtOrTax_AndIsNoLongerHeld()
    {
        var data = new CompanyData();
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1", IssueDate = SaleDate, DueDate = SaleDate.AddDays(30),
            OriginalCurrency = "USD", Subtotal = 100m, TaxAmount = 13m, SecurityDeposit = 50m,
            Total = 163m, TotalUSD = 163m, Balance = 163m, BalanceUSD = 163m, Status = InvoiceStatus.Sent
        };
        data.Invoices.Add(invoice);

        Assert.Equal(13m, BadDebts.TaxPart(data, invoice));
        WriteOff(data, invoice);

        var lookup = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        Assert.Equal(100m, RefundAggregator.GetBadDebtsPreTaxInDateRangeDisplay(
            data.Payments, lookup, new DateTime(2024, 1, 1), new DateTime(2024, 12, 31), (usd, _) => usd));
        Assert.Equal(0m, SecurityDeposits.StillHeld(invoice, data.Payments, data.Revenues));
    }

    // Credit note 30, write off 70, delete the write-off: 70 is owed again.
    [Fact]
    public void RemovingTheWriteOff_AfterACreditNote_IsOwedAgain()
    {
        var (data, invoice, _) = InvoicedSale(paid: 0m);
        data.Payments.Add(new Payment
        {
            Id = "PAY-50", InvoiceId = invoice.Id, CustomerId = "CUS-1", Date = SaleDate.AddDays(2),
            Amount = -30m, AmountUSD = -30m, OriginalCurrency = "USD", IsRefund = true, IsCreditNote = true
        });
        BadDebts.Recalculate(data, invoice);
        var writeOff = WriteOff(data, invoice);
        Assert.Equal(InvoiceStatus.WrittenOff, invoice.Status);

        data.Payments.Remove(writeOff);
        BadDebts.Recalculate(data, invoice);

        Assert.NotEqual(InvoiceStatus.WrittenOff, invoice.Status);
        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Equal(70m, invoice.Balance);
        Assert.True(BadDebts.CanWriteOff(invoice));
    }

    // Pay 60, write off 40, delete the 60 payment: 60 is owed again.
    [Fact]
    public void RemovingThePayment_UnderAWriteOff_IsOwedAgain()
    {
        var (data, invoice, _) = InvoicedSale(paid: 60m);
        WriteOff(data, invoice);

        data.Payments.Remove(data.Payments.Single(p => !p.IsRefund));
        BadDebts.Recalculate(data, invoice);

        Assert.NotEqual(InvoiceStatus.WrittenOff, invoice.Status);
        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Equal(60m, invoice.Balance);
        Assert.True(BadDebts.CanWriteOff(invoice));
    }

    // A return on a written-off invoice takes off nothing more: the write-off already took the revenue and tax off.
    [Fact]
    public void Return_OnAWrittenOffInvoice_IssuesNoCreditNote()
    {
        var (data, invoice, sale) = InvoicedSale(paid: 0m);
        WriteOff(data, invoice);
        var returnRecord = new Return
        {
            Id = "RET-1", OriginalTransactionId = sale.Id, ReturnType = "Customer", ReturnDate = new DateTime(2024, 7, 1),
            RefundAmount = 50m, Status = ReturnStatus.Completed
        };
        data.Returns.Add(returnRecord);

        var refund = ReturnRefunds.Record(data, returnRecord);

        Assert.Null(refund);
        Assert.DoesNotContain(data.Payments, p => p.IsCreditNote && !p.IsBadDebt);
    }

    [Fact]
    public void CanWriteOff_OnlyWhenSomethingIsOwed()
    {
        Invoice Owing(InvoiceStatus status, decimal balance) => new() { Status = status, Total = 100m, Balance = balance };

        Assert.False(BadDebts.CanWriteOff(Owing(InvoiceStatus.Draft, 100m)));
        Assert.False(BadDebts.CanWriteOff(Owing(InvoiceStatus.Cancelled, 100m)));
        Assert.False(BadDebts.CanWriteOff(Owing(InvoiceStatus.Paid, 0m)));
        Assert.False(BadDebts.CanWriteOff(Owing(InvoiceStatus.WrittenOff, 0m)));
        Assert.True(BadDebts.CanWriteOff(Owing(InvoiceStatus.Sent, 100m)));
    }

    // A total stored as 37.6629 and paid 37.66 reads as paid, so there is nothing to write off.
    [Fact]
    public void CanWriteOff_PaidWithAFractionOfACentLeft_IsFalse()
    {
        var invoice = new Invoice
        {
            Id = "INV-1", OriginalCurrency = "USD", Total = 37.6629m, TotalUSD = 37.6629m, Status = InvoiceStatus.Sent
        };
        var payments = new List<Payment> { new() { Id = "PAY-1", InvoiceId = "INV-1", Amount = 37.66m, AmountUSD = 37.66m, OriginalCurrency = "USD" } };
        InvoiceTotalsService.Recalculate(invoice, payments);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.True(invoice.Balance > 0);

        Assert.False(BadDebts.CanWriteOff(invoice));
        Assert.False(BadDebts.CanWriteOff(new Invoice { Id = "INV-2", OriginalCurrency = "USD", Total = 100m, Balance = 0.004m, Status = InvoiceStatus.Partial }));
    }

    [Fact]
    public void ToDisplayText_WrittenOff() =>
        Assert.Equal("Written Off", InvoiceStatus.WrittenOff.ToDisplayText());

    [Fact]
    public void PortalStatusOf_WrittenOff_IsCancelled()
    {
        var (_, invoice, _) = InvoicedSale(paid: 0m);
        invoice.Status = InvoiceStatus.WrittenOff;

        Assert.Equal("cancelled", PaymentPortalService.PortalStatusOf(invoice));
    }

    [Fact]
    public void Snapshot_WrittenOffInvoice_IsNotOwed()
    {
        var (data, invoice, _) = InvoicedSale(paid: 0m);
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        invoice.Status = InvoiceStatus.WrittenOff;

        var snapshot = ArgoBooks.Core.Services.Sync.SnapshotBuilder.Build(data);

        Assert.Equal(0m, Assert.Single(snapshot.Customers).Value);
    }
}
