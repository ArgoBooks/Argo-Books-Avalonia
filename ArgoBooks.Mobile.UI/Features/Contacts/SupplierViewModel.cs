using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>One supplier: spending this year and last, how to reach them, and their recent expenses. Tax numbers stay on the computer.</summary>
public sealed class SupplierViewModel : ContactDetailViewModel
{
    public const int MaxRows = 8;

    public SupplierViewModel(string id, IBooksHub? hub = null, IExternalLauncher? launcher = null) : base(id, hub, launcher)
    {
        Start();
    }

    public override string Title => ContactsText.Supplier;

    public override Geometry MissingIcon => Icons.Store;

    public override string MissingTitle => ContactsText.MissingSupplierTitle;

    protected override DetailContent? Build(PhoneSnapshot books, IReadOnlyList<PendingItem> pending)
    {
        if (books.Lists.Suppliers.FirstOrDefault(s => s.Id == Id) is not { } supplier)
            return null;
        var today = Today;
        var thisYear = ContactFigures.SpentWith(books, Id, today.Year);
        var lastYear = ContactFigures.SpentWith(books, Id, today.Year - 1);
        var owes = supplier.Owed > 0;

        var facts = new List<Fact>
        {
            new("Spent last year", Money.Display(lastYear)),
            new("Spent in all", Money.Display(supplier.TotalSpent))
        };
        if (supplier.LastActivity is { } last)
            facts.Add(new Fact("Last expense", ContactsText.Day(last, today)));
        if (owes)
            facts.Add(new Fact("Unpaid bills", Money.Display(supplier.Owed)));
        if (!string.IsNullOrWhiteSpace(supplier.PaymentTerms))
            facts.Add(new Fact("Payment terms", supplier.PaymentTerms.Trim()));
        if (supplier.IsContractor)
            facts.Add(new Fact("Type", "Contractor"));

        return new DetailContent
        {
            Name = supplier.Name,
            AvatarName = supplier.Name,
            Subtitle = ContactsText.Join([supplier.IsContractor ? "Contractor" : null, supplier.ContactPerson]),
            HeroLabel = ContactsText.SpentThisYear,
            HeroAmount = thisYear,
            PillText = owes ? "Unpaid bills" : null,
            PillKind = PillKind.Warning,
            HeroNote = lastYear > 0 ? $"{Money.Display(lastYear)} last year" : "Nothing last year",
            ContactLines = ContactLinesFor(supplier.Phone, supplier.Email, supplier.Address, supplier.Website, supplier.ContactPerson),
            Facts = facts,
            Sections = ExpenseSection(books, pending, today) is { } section ? [section] : [],
            Notes = supplier.Notes
        };
    }

    private DetailSection? ExpenseSection(PhoneSnapshot books, IReadOnlyList<PendingItem> pending, DateOnly today)
    {
        var rows = PendingLinks.Waiting(pending, books)
            .Where(i => i.Kind == PhoneOpKinds.ExpenseAdd && PendingLinks.Data<TransactionAddData>(i)?.CounterpartyId == Id)
            .Select(i => PendingRow(i, PendingLinks.Data<TransactionAddData>(i) is { } d ? ContactsText.First(d.Description, i.Title) ?? i.Title : i.Title,
                Icons.ShoppingBag, MoneyDirection.Out))
            .ToList();
        var expenses = ContactFigures.ExpensesFrom(books, Id).OrderByDescending(t => t.Date).ToList();
        rows.AddRange(expenses.Take(Math.Max(0, MaxRows - rows.Count)).Select(t => TransactionRow(t, today)));
        var shown = rows.Count(r => r.Pending is null);
        return rows.Count == 0 ? null : new DetailSection(ContactsText.SectionExpenses, rows,
            expenses.Count > shown ? $"Showing {shown} of {expenses.Count} expenses" : null);
    }
}
