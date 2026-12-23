using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.More;

/// <summary>Where an item made on this phone opens: its record once booked, the item while it waits, and the editor that sends it again.</summary>
public static class PendingRoutes
{
    /// <summary>The page a tap opens: the booked record, the drafts to finish, or the item while it waits.</summary>
    public static string Open(PendingItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.State == PendingState.Draft)
            return Routes.Drafts + "?open=" + Uri.EscapeDataString(item.Id);
        if (item.State != PendingState.Booked)
            return Routes.Pending(item.Id);
        return RecordRoute(item) ?? Routes.Pending(item.Id);
    }

    /// <summary>The editor that changes the item and saves it again under the same id, or null when the phone can't change this kind.</summary>
    public static string? Edit(PendingItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.CanEdit)
            return null;
        if (item.State == PendingState.Draft)
            return Open(item);
        var edit = "edit=" + Uri.EscapeDataString(item.Id);
        return item.Kind switch
        {
            PhoneOpKinds.ExpenseAdd => Routes.NewTransaction + "?kind=expense&" + edit,
            PhoneOpKinds.RevenueAdd => Routes.NewTransaction + "?kind=revenue&" + edit,
            PhoneOpKinds.TripAdd => Routes.NewTrip + "?" + edit,
            PhoneOpKinds.InvoiceCreate => Routes.NewInvoice + "?" + edit,
            PhoneOpKinds.PaymentRecord when InvoiceOf(item) is { } invoice => Routes.Invoice(invoice) + "?action=payment&" + edit,
            _ => null
        };
    }

    private static string? RecordRoute(PendingItem item)
    {
        var result = item.Result;
        if (result is { RecordId: { Length: > 0 } id })
        {
            switch (result.RecordKind)
            {
                case PhoneRecordKinds.Expense or PhoneRecordKinds.Revenue:
                    return Routes.Transaction(id);
                case PhoneRecordKinds.Invoice:
                    return Routes.Invoice(id);
                case PhoneRecordKinds.Trip:
                    return Routes.Trip(id);
            }
        }
        return item.Kind switch
        {
            PhoneOpKinds.PaymentRecord or PhoneOpKinds.InvoiceRemind when InvoiceOf(item) is { } invoice => Routes.Invoice(invoice),
            PhoneOpKinds.ReceiptAttach when TransactionOf(item) is { } transaction => Routes.Transaction(transaction),
            _ => null
        };
    }

    private static string? InvoiceOf(PendingItem item) => Read(item, op => item.Kind == PhoneOpKinds.PaymentRecord
        ? op.DataAs<PaymentRecordData>().InvoiceId
        : op.DataAs<InvoiceRemindData>().InvoiceId);

    private static string? TransactionOf(PendingItem item) => Read(item, op => op.DataAs<ReceiptAttachData>().TransactionId);

    private static string? Read(PendingItem item, Func<PhoneOp, string?> read)
    {
        if (item.Op is not { } op)
            return null;
        try
        {
            var value = read(op);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
