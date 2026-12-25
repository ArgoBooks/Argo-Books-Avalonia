using System.Text.Json;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Shared.Mobile.V2;

// The title, amount and date lists show for an item, worked out once when it is saved so they don't change as the books do.
public static class PendingDescriber
{
    public const string DraftTitle = "Receipt photo";

    public static (string Title, decimal? Amount, DateOnly? Date) Describe(string kind, PhoneOp? op, PhoneSnapshot? books)
    {
        if (op == null)
            return (DraftTitle, null, null);

        try
        {
            return kind switch
            {
                PhoneOpKinds.ExpenseAdd => DescribeTransaction(op.DataAs<TransactionAddData>(), isExpense: true, books),
                PhoneOpKinds.RevenueAdd => DescribeTransaction(op.DataAs<TransactionAddData>(), isExpense: false, books),
                PhoneOpKinds.TripAdd => DescribeTrip(op.DataAs<TripAddData>()),
                PhoneOpKinds.ReceiptAttach => DescribeAttach(op.DataAs<ReceiptAttachData>(), books),
                PhoneOpKinds.PaymentRecord => DescribePayment(op.DataAs<PaymentRecordData>(), books),
                PhoneOpKinds.InvoiceCreate => DescribeInvoice(op.DataAs<InvoiceCreateData>(), books),
                PhoneOpKinds.InvoiceRemind => DescribeReminder(op.DataAs<InvoiceRemindData>(), books),
                _ => (KindName(kind), null, null)
            };
        }
        catch (JsonException)
        {
            return (KindName(kind), null, null);
        }
    }

    // What a kind is called when nothing better is known.
    public static string KindName(string kind) => kind switch
    {
        PhoneOpKinds.ExpenseAdd => "Expense",
        PhoneOpKinds.RevenueAdd => "Revenue",
        PhoneOpKinds.TripAdd => "Trip",
        PhoneOpKinds.ReceiptAttach => "Receipt",
        PhoneOpKinds.PaymentRecord => "Payment",
        PhoneOpKinds.InvoiceCreate => "New invoice",
        PhoneOpKinds.InvoiceRemind => "Invoice reminder",
        _ => "Item"
    };

    private static (string, decimal?, DateOnly?) DescribeTransaction(TransactionAddData data, bool isExpense, PhoneSnapshot? books)
    {
        var name = FirstText(data.CounterpartyName,
            isExpense
                ? books?.Lists.Suppliers.FirstOrDefault(s => s.Id == data.CounterpartyId)?.Name
                : books?.Lists.Customers.FirstOrDefault(c => c.Id == data.CounterpartyId)?.Name,
            data.Description,
            data.Lines.FirstOrDefault()?.Description,
            books?.Lists.Products.FirstOrDefault(p => p.Id == data.ProductId)?.CategoryName,
            data.NewCategoryName);
        return (name ?? (isExpense ? "Expense" : "Revenue"), data.Total, data.Date);
    }

    private static (string, decimal?, DateOnly?) DescribeTrip(TripAddData data) =>
        (FirstText(data.WhereTo, data.Purpose) ?? "Trip", null, data.Date);

    private static (string, decimal?, DateOnly?) DescribeAttach(ReceiptAttachData data, PhoneSnapshot? books)
    {
        var record = books?.Lists.Transactions.FirstOrDefault(t => t.Id == data.TransactionId);
        var name = record == null ? null : FirstText(record.CounterpartyName, record.Description);
        return (name == null ? "Receipt" : $"Receipt for {name}", null, record?.Date);
    }

    private static (string, decimal?, DateOnly?) DescribePayment(PaymentRecordData data, PhoneSnapshot? books)
    {
        var invoice = books?.Lists.Invoices.FirstOrDefault(i => i.Id == data.InvoiceId);
        return (invoice == null ? "Payment" : $"Payment on {invoice.Number}", data.Amount, data.Date);
    }

    private static (string, decimal?, DateOnly?) DescribeInvoice(InvoiceCreateData data, PhoneSnapshot? books)
    {
        var name = FirstText(data.NewCustomer?.Name, books?.Lists.Customers.FirstOrDefault(c => c.Id == data.CustomerId)?.Name);
        return (name ?? "New invoice", data.PhoneEstimate?.Total, data.IssueDate);
    }

    private static (string, decimal?, DateOnly?) DescribeReminder(InvoiceRemindData data, PhoneSnapshot? books)
    {
        var invoice = books?.Lists.Invoices.FirstOrDefault(i => i.Id == data.InvoiceId);
        return (invoice == null ? "Invoice reminder" : $"Reminder for {invoice.Number}", null, null);
    }

    private static string? FirstText(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
