using System.Text.Json;
using System.Windows.Input;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>One row in a contacts list or a detail section, shown with m:ListRow; Route is where a tap goes.</summary>
public sealed class ContactRow
{
    public required string Key { get; init; }

    public string? Route { get; init; }

    public required string Title { get; init; }

    public string? Subtitle { get; init; }

    /// <summary>The name the avatar takes its initials and tint from, when it differs from the title.</summary>
    public string? AvatarName { get; init; }

    public Geometry? Icon { get; init; }

    public int IconTint { get; init; }

    public decimal? Amount { get; init; }

    public MoneyDirection Direction { get; init; }

    public string? ValueText { get; init; }

    public string? Meta { get; init; }

    public string? PillText { get; init; }

    public PillKind PillKind { get; init; }

    public Geometry? PillIcon { get; init; }

    public bool PillBusy { get; init; }

    public bool HasReceipt { get; init; }

    public bool ShowChevron { get; init; }

    /// <summary>The phone item behind the row, when it is not in the books yet.</summary>
    public PendingItem? Pending { get; init; }

    public bool ShowDivider { get; internal set; }

    public ICommand? Open { get; internal set; }

    /// <summary>Puts the short list words and the engine's colours on a row for an item made on this phone.</summary>
    public static (string Text, PillKind Kind, Geometry? Icon, bool Busy) PendingPill(PendingItem item)
    {
        var (kind, icon, busy) = StatusPill.StyleFor(item.State);
        return (PendingText.Short(item), kind, icon, busy);
    }
}

/// <summary>Reads what a phone item is about, so it can be shown with the customer, supplier or invoice it belongs to.</summary>
public static class PendingLinks
{
    /// <summary>Items still on their way, plus booked ones the books on the phone don't show yet.</summary>
    public static IEnumerable<PendingItem> Waiting(IEnumerable<PendingItem> items, PhoneSnapshot? books) =>
        items.Where(i => i.Op is not null && (i.State != PendingState.Booked || !IsInBooks(i, books)));

    /// <summary>The suppliers, or the customers, that waiting phone items name and the books don't hold yet, once each by name, with the first item that names them.</summary>
    public static IEnumerable<(PendingItem Item, string Name, string? Contact)> NewPeople(IEnumerable<PendingItem> items, PhoneSnapshot books, bool suppliers)
    {
        var known = (suppliers ? books.Lists.Suppliers.Select(s => s.Name) : books.Lists.Customers.Select(c => c.Name))
            .Select(n => n.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Waiting(items, books))
        {
            var (name, contact) = item.Kind switch
            {
                PhoneOpKinds.ExpenseAdd when suppliers => Named(Data<TransactionAddData>(item)),
                PhoneOpKinds.RevenueAdd when !suppliers => Named(Data<TransactionAddData>(item)),
                PhoneOpKinds.InvoiceCreate when !suppliers => Invoiced(Data<InvoiceCreateData>(item)),
                _ => (null, null)
            };
            if (string.IsNullOrEmpty(name) || !known.Add(name))
                continue;
            yield return (item, name, contact);
        }
    }

    private static (string? Name, string? Contact) Named(TransactionAddData? data) =>
        data is { CounterpartyName: { } name } && string.IsNullOrWhiteSpace(data.CounterpartyId) ? (name.Trim(), null) : (null, null);

    private static (string? Name, string? Contact) Invoiced(InvoiceCreateData? data) =>
        data is { CustomerId: null, NewCustomer: { } person } ? (person.Name.Trim(), ContactsText.First(person.Email, person.Phone)) : (null, null);

    public static T? Data<T>(PendingItem item) where T : class
    {
        if (item.Op is not { } op)
            return null;
        try
        {
            return op.DataAs<T>();
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    // A booked item is in the books once a record carries its id, so it would show twice otherwise.
    private static bool IsInBooks(PendingItem item, PhoneSnapshot? books)
    {
        if (books is null)
            return false;
        var recordId = item.Result?.RecordId;
        var lists = books.Lists;
        return item.Kind switch
        {
            PhoneOpKinds.ExpenseAdd or PhoneOpKinds.RevenueAdd =>
                lists.Transactions.Any(t => t.PhoneUid == item.Id || (recordId is not null && t.Id == recordId)),
            PhoneOpKinds.InvoiceCreate =>
                lists.Invoices.Any(i => i.PhoneUid == item.Id || (recordId is not null && i.Id == recordId)),
            PhoneOpKinds.PaymentRecord =>
                lists.Invoices.Any(i => i.Payments.Any(p => p.PhoneUid == item.Id || (recordId is not null && p.Id == recordId))),
            _ => true
        };
    }
}
