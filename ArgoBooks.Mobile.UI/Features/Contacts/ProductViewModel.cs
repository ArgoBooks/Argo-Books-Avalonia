using System.Globalization;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>One product or service: price, cost and margin, stock, this year's sales and purchases, and where it last moved.</summary>
public sealed class ProductViewModel : ContactDetailViewModel
{
    public const int MaxRows = 5;

    private string _title = ContactsText.Product;

    public ProductViewModel(string id, IBooksHub? hub = null, IExternalLauncher? launcher = null) : base(id, hub, launcher)
    {
        Start();
    }

    public override string Title => _title;

    public override Geometry MissingIcon => Icons.Inventory;

    public override string MissingTitle => ContactsText.MissingProductTitle;

    protected override DetailContent? Build(PhoneSnapshot books, IReadOnlyList<PendingItem> pending)
    {
        if (books.Lists.Products.FirstOrDefault(p => p.Id == Id) is not { } product)
            return null;
        _title = ProductsViewModel.IsProduct(product) ? ContactsText.Product : ContactsText.Service;
        OnPropertyChanged(nameof(Title));
        var today = Today;
        var bought = ProductsViewModel.IsBought(product);
        var price = bought ? product.CostPrice : product.UnitPrice;
        var stock = ProductsViewModel.ShowsStock(product);

        var facts = new List<Fact>();
        if (!bought && product.CostPrice > 0)
            facts.Add(new Fact("Cost".Translate(), Money.Display(product.CostPrice)));
        if (!bought && product.UnitPrice > 0 && product.CostPrice > 0)
            facts.Add(new Fact("Margin".Translate(), MarginText(product.UnitPrice, product.CostPrice)));
        if (stock)
        {
            if (product.Available is { } available && available != product.InStock)
                facts.Add(new Fact("Available".Translate(), ProductsViewModel.Quantity(available)));
            facts.Add(new Fact("Reorder at".Translate(), ProductsViewModel.Quantity(product.ReorderPoint)));
        }
        facts.Add(Moved(books, product, SnapTransactionKind.Revenue, ContactsText.SoldThisYear, today));
        facts.Add(Moved(books, product, SnapTransactionKind.Expense, ContactsText.BoughtThisYear, today));
        if (!string.IsNullOrWhiteSpace(product.CategoryName))
            facts.Add(new Fact("Category".Translate(), product.CategoryName));
        facts.Add(new Fact("Kind".Translate(), KindText(product)));
        if (!string.IsNullOrWhiteSpace(product.Unit) && !string.Equals(product.Unit, "Each", StringComparison.OrdinalIgnoreCase))
            facts.Add(new Fact("Sold by".Translate(), product.Unit));
        if (!string.Equals(product.Status, "Active", StringComparison.OrdinalIgnoreCase) && product.Status.Length > 0)
            facts.Add(new Fact("Status".Translate(), ContactsText.StatusText(product.Status)));

        var sections = new List<DetailSection>();
        if (product.SupplierId is { } supplierId && books.Lists.Suppliers.FirstOrDefault(s => s.Id == supplierId) is { } supplier)
        {
            sections.Add(new DetailSection(ContactsText.Supplier,
            [
                new ContactRow { Key = supplier.Id, Route = Routes.Supplier(supplier.Id), Title = supplier.Name, Subtitle = "Usually bought from".Translate(), ShowChevron = true }
            ]));
        }
        if (ActivitySection(books, product, today) is { } activity)
            sections.Add(activity);

        var pill = ProductsViewModel.StockPill(product);
        return new DetailContent
        {
            Name = product.Name,
            Icon = ProductsViewModel.IconFor(product),
            IconTint = Names.TintIndex(product.CategoryName ?? product.Name),
            Subtitle = ContactsText.Join([product.Sku, product.CategoryName]),
            HeroLabel = bought ? "Cost".Translate() : "Price".Translate(),
            HeroAmount = price > 0 ? price : null,
            HeroText = price > 0 ? null : "No set price".Translate(),
            PillText = pill,
            PillKind = PillKind.Warning,
            HeroNote = stock ? "{0} in stock".TranslateFormat(ProductsViewModel.Quantity(product.InStock ?? 0)) : null,
            Facts = facts,
            Sections = sections,
            NotesTitle = ContactsText.SectionDescription,
            Notes = product.Description
        };
    }

    /// <summary>"$207.02 (19.6%)": what the price leaves over the cost, and that as a share of the price.</summary>
    public static string MarginText(decimal price, decimal cost)
    {
        var margin = price - cost;
        var percent = margin / price * 100m;
        return $"{Money.Display(margin)} ({percent.ToString("0.#", CultureInfo.CurrentCulture)}%)";
    }

    private static Fact Moved(PhoneSnapshot books, SnapProduct product, SnapTransactionKind kind, string label, DateOnly today)
    {
        var (quantity, amount, count) = ContactFigures.LinesFor(books, product.Id, kind, today.Year);
        return count == 0
            ? new Fact(label, "None".Translate())
            : new Fact(label, "{0} for {1}".TranslateFormat(ProductsViewModel.Quantity(quantity), Money.Display(amount)), "Before tax".Translate());
    }

    private static string KindText(SnapProduct product) => product.Type switch
    {
        "Expense" => ProductsViewModel.IsProduct(product) ? "Product you buy".Translate() : "Service you buy".Translate(),
        "Rental" => "Rented out".Translate(),
        _ => ProductsViewModel.IsProduct(product) ? "Product you sell".Translate() : "Service you sell".Translate()
    };

    private static DetailSection? ActivitySection(PhoneSnapshot books, SnapProduct product, DateOnly today)
    {
        var moved = books.Lists.Transactions
            .Where(t => t.Lines.Any(l => l.ProductId == product.Id))
            .OrderByDescending(t => t.Date)
            .ToList();
        if (moved.Count == 0)
            return null;
        var rows = moved.Take(MaxRows).Select(t =>
        {
            var lines = t.Lines.Where(l => l.ProductId == product.Id).ToList();
            var quantity = lines.Sum(l => l.Quantity);
            var unit = lines[0].UnitPrice;
            return new ContactRow
            {
                Key = t.Id,
                Route = Routes.Transaction(t.Id),
                Title = ContactsText.First(t.CounterpartyName, t.Description) ?? product.Name,
                Subtitle = ContactsText.Join([
                    t.Pending ? $"{ProductsViewModel.Quantity(quantity)} × {ContactsText.Foreign(unit, t.Currency)}" : $"{ProductsViewModel.Quantity(quantity)} × {Money.Display(unit)}",
                    ContactsText.Day(t.Date, today)]),
                Icon = t.Kind == SnapTransactionKind.Revenue ? Icons.Sell : Icons.ShoppingBag,
                IconTint = t.Kind == SnapTransactionKind.Revenue ? -1 : 5,
                Amount = t.Pending ? null : lines.Sum(l => l.Amount),
                ValueText = t.Pending ? ContactsText.Foreign(lines.Sum(l => l.Amount), t.Currency) : null,
                Direction = t.Kind == SnapTransactionKind.Revenue ? MoneyDirection.In : MoneyDirection.Out
            };
        }).ToList();
        return new DetailSection(ContactsText.SectionActivity, rows,
            moved.Count > rows.Count ? "Showing {0} of {1} sales and purchases".TranslateFormat(rows.Count, moved.Count) : null);
    }
}
