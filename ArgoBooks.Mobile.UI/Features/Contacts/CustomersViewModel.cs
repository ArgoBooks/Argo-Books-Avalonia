using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>Customers: search, Owes you and Overdue chips, sort by name, balance owed or recent activity.</summary>
public sealed class CustomersViewModel : ContactListViewModel
{
    public const string OwingChip = "owing";
    public const string OverdueChip = "overdue";
    public const int SortByName = 0;
    public const int SortByBalance = 1;
    public const int SortByRecent = 2;

    public CustomersViewModel(IBooksHub? hub = null, IExternalLauncher? launcher = null) : base(hub, launcher)
    {
        Start(
            [(OwingChip, ContactsText.ChipOwesYou, "owing"), (OverdueChip, ContactsText.ChipOverdue, "owing")],
            [ContactsText.SortName, ContactsText.SortBalance, ContactsText.SortRecent]);
    }

    public override string Title => ContactsText.Customers;

    public override string SearchHint => ContactsText.SearchCustomers;

    public override Geometry EmptyIcon => Icons.Group;

    public override string EmptyTitle => ContactsText.NoCustomersTitle;

    public override string EmptyMessage => ContactsText.NoCustomersMessage;

    public override string? EmptyActionText => ContactsText.NewInvoice;

    public override string AddText => ContactsText.NewCustomer;

    protected override bool CanAdd => Books?.Supports(PhoneOpKinds.InvoiceCreate) == true;

    protected override void RunEmptyActionCore() => Navigate(Routes.NewInvoice);

    /// <summary>A customer is added with their first invoice, so this starts one, for the name searched for when nobody matched it.</summary>
    protected override void RunAddCore() => Navigate(NewInvoiceFor(Search));

    public static string NewInvoiceFor(string? name) =>
        string.IsNullOrWhiteSpace(name) ? Routes.NewInvoice : Routes.NewInvoice + "?customerName=" + Uri.EscapeDataString(name.Trim());

    protected override void ApplyArguments(RouteRequest request)
    {
        SortIndex = request.Get("sort") switch
        {
            "balance" => SortByBalance,
            "recent" => SortByRecent,
            _ => SortIndex
        };
        if (request.Get("filter") is "owing" or "overdue")
            CheckChip(request.Get("filter")!);
    }

    protected override ContactListResult Build(PhoneSnapshot books, IReadOnlyList<PendingItem> pending, string search)
    {
        var today = Today;
        var byName = StringComparer.CurrentCultureIgnoreCase;
        var owing = AnyOn(OwingChip);
        var visible = books.Lists.Customers
            .Where(c => Matches(search, c.Name, c.CompanyName, c.Email, c.Phone))
            .Where(c => !owing || (IsOn(OwingChip) && c.Balance > 0) || (IsOn(OverdueChip) && c.Overdue > 0));
        visible = SortIndex switch
        {
            SortByBalance => visible.OrderByDescending(c => c.Balance).ThenByDescending(c => c.Overdue).ThenBy(c => c.Name, byName),
            SortByRecent => visible.OrderByDescending(c => c.LastActivity ?? DateOnly.MinValue).ThenBy(c => c.Name, byName),
            _ => visible.OrderBy(c => c.Name, byName)
        };
        var customers = visible.ToList();

        var rows = new List<ContactRow>();
        // Someone new from this phone owes nothing yet, so they only show while no balance chip is on.
        if (!owing)
            rows.AddRange(NewCustomerRows(books, pending, search));
        rows.AddRange(customers.Select(c => Row(c, today)));

        var owed = customers.Sum(c => c.Balance);
        var count = ContactsText.Count(rows.Count, "1 customer".Translate(), "{0} customers".Translate());
        var summary = owed > 0 ? "{0} · {1} owed".TranslateFormat(count, Money.Display(owed)) : count;
        return new ContactListResult(rows, books.Lists.Customers.Count + rows.Count - customers.Count, summary);
    }

    private ContactRow Row(SnapCustomer customer, DateOnly today)
    {
        var parts = new List<string?> { ContactsText.First(customer.CompanyName, customer.Email, customer.Phone) };
        if (SortIndex == SortByRecent && customer.LastActivity is { } last)
            parts.Add(ContactsText.Day(last, today));
        if (!string.Equals(customer.Status, "Active", StringComparison.OrdinalIgnoreCase) && customer.Status.Length > 0)
            parts.Add(ContactsText.StatusText(customer.Status));
        var overdue = customer.Overdue > 0;
        return new ContactRow
        {
            Key = customer.Id,
            Route = Routes.Customer(customer.Id),
            Title = customer.Name,
            Subtitle = ContactsText.Join(parts),
            Amount = customer.Balance > 0 ? customer.Balance : null,
            PillText = overdue ? ContactsText.ChipOverdue : null,
            PillKind = PillKind.Critical,
            PillIcon = overdue ? Icons.WarningOutline : null,
            Meta = !overdue && customer.Pending && customer.Balance > 0 ? ContactsText.RatePending : null
        };
    }

    private static IEnumerable<ContactRow> NewCustomerRows(PhoneSnapshot books, IReadOnlyList<PendingItem> pending, string search)
    {
        foreach (var (item, name, contact) in PendingLinks.NewPeople(pending, books, suppliers: false))
        {
            if (!Matches(search, name, contact))
                continue;
            var (text, kind, icon, busy) = ContactRow.PendingPill(item);
            yield return new ContactRow
            {
                Key = item.Id,
                Route = Routes.Pending(item.Id),
                Title = name,
                Subtitle = ContactsText.Join([contact, ContactsText.MadeOnPhone]),
                Pending = item,
                PillText = text,
                PillKind = kind,
                PillIcon = icon,
                PillBusy = busy
            };
        }
    }
}
