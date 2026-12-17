using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>A receipt whose sale or purchase is in a filed sales tax period can't be switched to the other side.</summary>
public class ReceiptTypeSwitchFiledTests
{
    private static CompanyData BooksWithQ1Filed()
    {
        var data = new CompanyData();
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 3, 31), DueDate = new DateTime(2026, 4, 30), Currency = "USD", Unlocked = false
        });
        return data;
    }

    [Fact]
    public void ReceiptSwitch_WithPurchaseInFiledPeriod_IsLocked()
    {
        var data = BooksWithQ1Filed();
        data.Expenses.Add(new Expense { Id = "PUR-1", Date = new DateTime(2026, 2, 10) });
        data.Expenses.Add(new Expense { Id = "PUR-2", Date = new DateTime(2026, 5, 10) });
        var filed = new Receipt { Id = "RCP-1", TransactionId = "PUR-1", TransactionType = "Expense" };
        var open = new Receipt { Id = "RCP-2", TransactionId = "PUR-2", TransactionType = "Expense" };

        Assert.Contains("Q1 2026", ReceiptTypeSwitchService.FiledReason(data, filed));
        Assert.Null(ReceiptTypeSwitchService.FiledReason(data, open));
    }

    [Fact]
    public void ReceiptSwitch_WithSaleInFiledPeriod_IsLocked()
    {
        var data = BooksWithQ1Filed();
        data.Revenues.Add(new Revenue { Id = "SAL-1", Date = new DateTime(2026, 2, 10) });
        var receipt = new Receipt { Id = "RCP-1", TransactionId = "SAL-1", TransactionType = "Revenue" };

        Assert.Contains("Q1 2026", ReceiptTypeSwitchService.FiledReason(data, receipt));
    }
}
