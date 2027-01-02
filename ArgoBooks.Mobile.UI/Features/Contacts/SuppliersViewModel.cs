using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>Suppliers with what was spent with each this year; sort by name, spending or recent activity.</summary>
public sealed class SuppliersViewModel : ContactListViewModel
{
    public const string ContractorsChip = "contractors";
    public const int SortByName = 0;
    public const int SortBySpending = 1;
    public const int SortByRecent = 2;

    public SuppliersViewModel(IBooksHub? hub = null, IExternalLauncher? launcher = null) : base(hub, launcher)
    {
        Start(
            [(ContractorsChip, ContactsText.ChipContractors, "kind")],
            [ContactsText.SortName, ContactsText.SortSpending, ContactsText.SortRecent]);
    }

    public override string Title => ContactsText.Suppliers;

    public override string SearchHint => ContactsText.SearchSuppliers;

    public override Geometry EmptyIcon => Icons.Store;

    public override string EmptyTitle => ContactsText.NoSuppliersTitle;

    public override string EmptyMessage => ContactsText.NoSuppliersMessage;

    public override string AddText => ContactsText.NewSupplier;

    protected override bool CanAdd => Books?.Supports(PhoneOpKinds.ExpenseAdd) == true;

    /// <summary>A supplier is added with their first expense, so this starts one, for the name searched for when nobody matched it.</summary>
    protected override void RunAddCore() => Navigate(NewExpenseFor(Search));

    public static string NewExpenseFor(string? name) =>
        string.IsNullOrWhiteSpace(name) ? Routes.NewExpense : Routes.NewExpense + "&counterpartyName=" + Uri.EscapeDataString(name.Trim());

    protected override void ApplyArguments(RouteRequest request)
    {
        SortIndex = request.Get("sort") switch
        {
            "spending" => SortBySpending,
            "recent" => SortByRecent,
            _ => SortIndex
        };
        if (request.Get("filter") == "contractors")
            CheckChip(ContractorsChip);
    }

    protected override ContactListResult Build(PhoneSnapshot books, IReadOnlyList<PendingItem> pending, string search)
    {
        var today = Today;
        var spending = ContactFigures.SpendingIn(books, today.Year);
        decimal SpentBy(SnapSupplier s) => spending.GetValueOrDefault(s.Id);
        var byName = StringComparer.CurrentCultureIgnoreCase;
        var visible = books.Lists.Suppliers
            .Where(s => Matches(search, s.Name, s.ContactPerson, s.Email, s.Phone, s.Website))
            .Where(s => !IsOn(ContractorsChip) || s.IsContractor);
        visible = SortIndex switch
        {
            SortBySpending => visible.OrderByDescending(SpentBy).ThenBy(s => s.Name, byName),
            SortByRecent => visible.OrderByDescending(s => s.LastActivity ?? DateOnly.MinValue).ThenBy(s => s.Name, byName),
            _ => visible.OrderBy(s => s.Name, byName)
        };
        var suppliers = visible.ToList();
        var rows = new List<ContactRow>();
        // Someone new from this phone is no contractor until the computer says so, so they only show while that chip is off.
        if (!IsOn(ContractorsChip))
            rows.AddRange(NewSupplierRows(books, pending, search));
        var waiting = rows.Count;
        rows.AddRange(suppliers.Select(s => Row(s, SpentBy(s), today)));

        var spent = suppliers.Sum(SpentBy);
        var count = ContactsText.Count(rows.Count, "1 supplier".Translate(), "{0} suppliers".Translate());
        var summary = spent > 0 ? "{0} · {1} spent this year".TranslateFormat(count, Money.Display(spent)) : count;
        return new ContactListResult(rows, books.Lists.Suppliers.Count + waiting, summary);
    }

    private static IEnumerable<ContactRow> NewSupplierRows(PhoneSnapshot books, IReadOnlyList<PendingItem> pending, string search)
    {
        foreach (var (item, name, _) in PendingLinks.NewPeople(pending, books, suppliers: true))
        {
            if (!Matches(search, name))
                continue;
            var (text, kind, icon, busy) = ContactRow.PendingPill(item);
            yield return new ContactRow
            {
                Key = item.Id,
                Route = Routes.Pending(item.Id),
                Title = name,
                Subtitle = ContactsText.MadeOnPhone,
                Pending = item,
                PillText = text,
                PillKind = kind,
                PillIcon = icon,
                PillBusy = busy
            };
        }
    }

    private ContactRow Row(SnapSupplier supplier, decimal spentThisYear, DateOnly today)
    {
        var parts = new List<string?>
        {
            supplier.IsContractor ? "Contractor".Translate() : null,
            ContactsText.First(supplier.ContactPerson, supplier.Email, supplier.Phone, supplier.Website)
        };
        if (SortIndex == SortByRecent && supplier.LastActivity is { } last)
            parts.Add(ContactsText.Day(last, today));
        var owes = supplier.Owed > 0;
        return new ContactRow
        {
            Key = supplier.Id,
            Route = Routes.Supplier(supplier.Id),
            Title = supplier.Name,
            Subtitle = ContactsText.Join(parts),
            Amount = spentThisYear > 0 ? spentThisYear : null,
            Direction = MoneyDirection.Out,
            PillText = owes ? "Unpaid bills".Translate() : null,
            PillKind = PillKind.Warning
        };
    }
}
