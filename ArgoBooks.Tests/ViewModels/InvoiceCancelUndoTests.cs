using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// An Indian business's numbered invoice is cancelled rather than deleted, so GST's series has no gap:
/// it stays in the list with its number, while the revenue it booked and its rental link go as on a delete.
/// </summary>
public class InvoiceCancelUndoTests : ModalViewModelTestBase
{
    private const string Number = "INV/26-27/0438";

    private Invoice Seed()
    {
        Company.Settings.Company.Country = "India";
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Café Mocha Hospitality LLP" });

        var invoice = new Invoice
        {
            Id = Number,
            InvoiceNumber = Number,
            CustomerId = "CUS-1",
            IssueDate = new DateTime(2026, 12, 21),
            Total = 42480m,
            Status = InvoiceStatus.Sent,
            Series = new SeriesNumber { Kind = IndiaDocumentKind.TaxInvoice, Year = 2026, Number = 438 },
            LineItems = { new LineItem { Description = "Bar stool, sheesham", Quantity = 6, UnitPrice = 4500m, RentalRecordId = "REN-1" } }
        };
        Company.Invoices.Add(invoice);
        Company.Revenues.Add(new Revenue { Id = "REV-1", Amount = 42480m, InvoiceId = Number });
        Company.Rentals.Add(new RentalRecord { Id = "REN-1", InvoiceIds = { Number } });
        return invoice;
    }

    [Fact]
    public void Cancelling_KeepsTheInvoiceAndItsNumber()
    {
        var invoice = Seed();

        new InvoiceModalsViewModel().CancelInvoice(invoice);

        var kept = Assert.Single(Company.Invoices);
        Assert.Equal(Number, kept.InvoiceNumber);
        Assert.Equal(InvoiceStatus.Cancelled, kept.Status);
        Assert.Empty(Company.Revenues);
        Assert.Empty(Company.Rentals[0].InvoiceIds);
    }

    [Fact]
    public void UndoingTheCancel_PutsTheSaleBack()
    {
        var invoice = Seed();
        new InvoiceModalsViewModel().CancelInvoice(invoice);

        Undo();

        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.DoesNotContain(invoice.History, h => h.Action == "Cancelled");
        Assert.Equal(Number, Assert.Single(Company.Revenues).InvoiceId);
        Assert.Contains(Number, Company.Rentals[0].InvoiceIds);
    }

    [Fact]
    public void RedoingTheCancel_CancelsItAgain()
    {
        var invoice = Seed();
        new InvoiceModalsViewModel().CancelInvoice(invoice);
        Undo();

        Redo();

        Assert.Equal(InvoiceStatus.Cancelled, invoice.Status);
        Assert.Single(Company.Invoices);
        Assert.Empty(Company.Revenues);
    }
}
