using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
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
        var invoice = new Invoice { Total = 113m, TaxAmount = 13m, AmountPaid = 56.50m, OriginalCurrency = "USD" };
        Assert.Equal(6.50m, BadDebts.TaxPart(invoice, 56.50m));

        var untaxed = new Invoice { Total = 100m, OriginalCurrency = "USD" };
        Assert.Equal(0m, BadDebts.TaxPart(untaxed, 40m));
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
