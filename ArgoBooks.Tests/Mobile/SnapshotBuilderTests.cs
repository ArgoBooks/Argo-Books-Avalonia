using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Sync;
using Xunit;

namespace ArgoBooks.Tests.Mobile;

/// <summary>
/// The phone's customer list shows what each customer owes, which has to match the desktop's
/// Customers page rather than add up every invoice ever written.
/// </summary>
public class SnapshotBuilderTests
{
    [Fact]
    public void CustomerBalance_LeavesOutDraftAndCancelledInvoices()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "USD";
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        data.Invoices.Add(Invoice("INV-1", InvoiceStatus.Sent, 100m));
        data.Invoices.Add(Invoice("INV-2", InvoiceStatus.Draft, 50m));
        data.Invoices.Add(Invoice("INV-3", InvoiceStatus.Cancelled, 30m));

        var snapshot = SnapshotBuilder.Build(data);

        Assert.Equal(100m, Assert.Single(snapshot.Customers).Value);
    }

    private static Invoice Invoice(string id, InvoiceStatus status, decimal balance) => new()
    {
        Id = id,
        InvoiceNumber = id,
        CustomerId = "CUS-1",
        Status = status,
        IssueDate = DateTime.Today.AddDays(-5),
        DueDate = DateTime.Today.AddDays(25),
        OriginalCurrency = "USD",
        Total = balance,
        Balance = balance
    };
}
