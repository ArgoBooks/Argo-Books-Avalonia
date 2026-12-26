using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>Sums of the rows the contacts screens list, in the company's currency; rows still waiting for an exchange rate are left out.</summary>
public static class ContactFigures
{
    public static IEnumerable<SnapTransaction> SalesTo(PhoneSnapshot books, string customerId) =>
        books.Lists.Transactions.Where(t => t.Kind == SnapTransactionKind.Revenue && t.CounterpartyId == customerId);

    public static IEnumerable<SnapTransaction> ExpensesFrom(PhoneSnapshot books, string supplierId) =>
        books.Lists.Transactions.Where(t => t.Kind == SnapTransactionKind.Expense && t.CounterpartyId == supplierId);

    public static IEnumerable<SnapInvoice> InvoicesFor(PhoneSnapshot books, string customerId) =>
        books.Lists.Invoices.Where(i => i.CustomerId == customerId);

    /// <summary>What each supplier's expenses came to in a year, keyed by supplier id.</summary>
    public static Dictionary<string, decimal> SpendingIn(PhoneSnapshot books, int year) =>
        books.Lists.Transactions
            .Where(t => t.Kind == SnapTransactionKind.Expense && t.CounterpartyId is not null && !t.Pending && t.Date.Year == year)
            .GroupBy(t => t.CounterpartyId!)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Total));

    public static decimal SpentWith(PhoneSnapshot books, string supplierId, int year) =>
        ExpensesFrom(books, supplierId).Where(t => !t.Pending && t.Date.Year == year).Sum(t => t.Total);

    /// <summary>Every sale to the customer dated in the year, tax included, as the Revenue list adds them up.</summary>
    public static decimal BilledTo(PhoneSnapshot books, string customerId, int year) =>
        SalesTo(books, customerId).Where(t => !t.Pending && t.Date.Year == year).Sum(t => t.Total);

    /// <summary>Money the customer paid in the year: invoice payments less refunds, plus sales paid on the spot.</summary>
    public static decimal PaidBy(PhoneSnapshot books, string customerId, int year)
    {
        var payments = InvoicesFor(books, customerId)
            .Where(i => !i.Pending)
            .SelectMany(i => i.Payments)
            .Where(p => p.Date.Year == year && KindOf(p) is PaymentKind.Payment or PaymentKind.Refund)
            .Sum(p => p.Amount);
        var direct = SalesTo(books, customerId)
            .Where(t => !t.Pending && t.InvoiceId is null && t.IsPaid && (t.PaidDate ?? t.Date).Year == year)
            .Sum(t => t.Total);
        return payments + direct;
    }

    /// <summary>The earliest sale or sent invoice the phone can see for the customer.</summary>
    public static DateOnly? FirstSeen(PhoneSnapshot books, string customerId)
    {
        var sale = SalesTo(books, customerId).Select(t => (DateOnly?)t.Date).Min();
        var invoice = InvoicesFor(books, customerId).Where(i => !i.IsDraft).Select(i => (DateOnly?)i.IssueDate).Min();
        return (sale, invoice) switch
        {
            (null, var b) => b,
            (var a, null) => a,
            var (a, b) => a < b ? a : b
        };
    }

    /// <summary>True when the customer's lifetime sales are more than the sales the phone holds, so older history exists.</summary>
    public static bool HasOlderSales(PhoneSnapshot books, SnapCustomer customer)
    {
        if (customer.Pending)
            return false;
        var sales = SalesTo(books, customer.Id).ToList();
        var seen = sales.Sum(t => t.Total);
        return customer.LifetimeSales - seen > 0.01m * (sales.Count + 1);
    }

    /// <summary>How much of a product sold or was bought in a year: units, the lines' amounts before tax, and how many records.</summary>
    public static (decimal Quantity, decimal Amount, int Count) LinesFor(PhoneSnapshot books, string productId, SnapTransactionKind kind, int year)
    {
        decimal quantity = 0, amount = 0;
        var count = 0;
        foreach (var t in books.Lists.Transactions.Where(t => t.Kind == kind && !t.Pending && t.Date.Year == year))
        {
            var lines = t.Lines.Where(l => l.ProductId == productId).ToList();
            if (lines.Count == 0)
                continue;
            count++;
            quantity += lines.Sum(l => l.Quantity);
            amount += lines.Sum(l => l.Amount);
        }
        return (quantity, amount, count);
    }

    public enum PaymentKind { Payment, Refund, CreditNote, WriteOff }

    /// <summary>A write-off carries every flag, so it is checked first, then a credit note, then a refund.</summary>
    public static PaymentKind KindOf(SnapPayment payment) =>
        payment.IsBadDebt ? PaymentKind.WriteOff
        : payment.IsCreditNote ? PaymentKind.CreditNote
        : payment.IsRefund ? PaymentKind.Refund
        : PaymentKind.Payment;
}
