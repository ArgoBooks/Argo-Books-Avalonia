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

/// <summary>Products and services with price, cost and stock; chips for Products, Services and Low stock.</summary>
public sealed class ProductsViewModel : ContactListViewModel
{
    public const string ProductsChip = "products";
    public const string ServicesChip = "services";
    public const string LowStockChip = "lowstock";

    public ProductsViewModel(IBooksHub? hub = null, IExternalLauncher? launcher = null) : base(hub, launcher)
    {
        Start(
        [
            (ProductsChip, ContactsText.ChipProducts, "type"),
            (ServicesChip, ContactsText.ChipServices, "type"),
            (LowStockChip, ContactsText.ChipLowStock, "stock")
        ]);
    }

    public override string Title => ContactsText.Products;

    public override string SearchHint => ContactsText.SearchProducts;

    public override Geometry EmptyIcon => Icons.Inventory;

    public override string EmptyTitle => ContactsText.NoProductsTitle;

    public override string EmptyMessage => ContactsText.NoProductsMessage;

    protected override void ApplyArguments(RouteRequest request)
    {
        switch (request.Get("filter"))
        {
            case "products":
                CheckChip(ProductsChip);
                break;
            case "services":
                CheckChip(ServicesChip);
                break;
            case "lowstock":
                CheckChip(LowStockChip);
                break;
        }
    }

    protected override ContactListResult Build(PhoneSnapshot books, IReadOnlyList<PendingItem> pending, string search)
    {
        var typed = AnyOn("type");
        var items = books.Lists.Products
            .Where(p => Matches(search, p.Name, p.Sku, p.CategoryName, p.Description))
            .Where(p => !typed || (IsOn(ProductsChip) && IsProduct(p)) || (IsOn(ServicesChip) && !IsProduct(p)))
            .Where(p => !IsOn(LowStockChip) || NeedsRestock(p))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => p.Sku, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var rows = items.Select(Row).ToList();

        var low = items.Count(NeedsRestock);
        var count = ContactsText.Count(rows.Count, "1 item".Translate(), "{0} items".Translate());
        var summary = low > 0 ? "{0} · {1} low on stock".TranslateFormat(count, low.ToString("N0", PhoneLanguage.Culture)) : count;
        return new ContactListResult(rows, books.Lists.Products.Count, summary);
    }

    public static bool IsProduct(SnapProduct product) => !string.Equals(product.ItemType, "Service", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tracked items the computer marks as low or out of stock.</summary>
    public static bool NeedsRestock(SnapProduct product) =>
        ShowsStock(product) && product.StockStatus is "LowStock" or "OutOfStock";

    /// <summary>Stock matters for what the business sells or rents out; tracked purchase items carry no stock records of their own.</summary>
    public static bool ShowsStock(SnapProduct product) => product.TrackInventory && !IsBought(product);

    public static bool IsBought(SnapProduct product) => string.Equals(product.Type, "Expense", StringComparison.OrdinalIgnoreCase);

    public static Geometry IconFor(SnapProduct product) =>
        string.Equals(product.Type, "Rental", StringComparison.OrdinalIgnoreCase) ? Icons.Event
        : IsProduct(product) ? Icons.Inventory
        : Icons.Work;

    public static string Quantity(decimal value) =>
        value == decimal.Truncate(value) ? value.ToString("N0", CultureInfo.CurrentCulture) : value.ToString("N2", CultureInfo.CurrentCulture);

    /// <summary>"Low stock" or "Out of stock" for a tracked item that needs restocking, otherwise null.</summary>
    public static string? StockPill(SnapProduct product) => !ShowsStock(product) ? null : product.StockStatus switch
    {
        "LowStock" => "Low stock".Translate(),
        "OutOfStock" => "Out of stock".Translate(),
        _ => null
    };

    private static ContactRow Row(SnapProduct product)
    {
        var bought = IsBought(product);
        var price = bought ? product.CostPrice : product.UnitPrice;
        var pill = StockPill(product);
        var stock = ShowsStock(product) && product.InStock is { } held ? "{0} in stock".TranslateFormat(Quantity(held)) : null;
        var parts = new List<string?> { stock ?? product.Sku, product.CategoryName };
        if (!string.Equals(product.Status, "Active", StringComparison.OrdinalIgnoreCase) && product.Status.Length > 0)
            parts.Add(ContactsText.StatusText(product.Status));
        string? meta = null;
        if (pill is null)
            meta = bought ? (price > 0 ? "Cost".Translate() : null) : product.CostPrice > 0 && price > 0 ? "Cost {0}".TranslateFormat(Money.Display(product.CostPrice)) : null;
        return new ContactRow
        {
            Key = product.Id,
            Route = Routes.Product(product.Id),
            Title = product.Name,
            Subtitle = ContactsText.Join(parts) ?? (IsProduct(product) ? ContactsText.Product : ContactsText.Service),
            Icon = IconFor(product),
            IconTint = Names.TintIndex(product.CategoryName ?? product.Name),
            Amount = price > 0 ? price : null,
            Direction = bought ? MoneyDirection.Out : MoneyDirection.None,
            Meta = meta,
            PillText = pill,
            PillKind = PillKind.Warning
        };
    }
}
