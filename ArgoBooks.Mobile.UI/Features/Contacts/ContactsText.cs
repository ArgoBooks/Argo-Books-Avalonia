using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>Every word the customer, supplier, product and quote screens show, in one place for translation.</summary>
public static class ContactsText
{
    public const string Customers = "Customers";
    public const string Customer = "Customer";
    public const string Suppliers = "Suppliers";
    public const string Supplier = "Supplier";
    public const string Products = "Products and services";
    public const string Product = "Product";
    public const string Service = "Service";
    public const string Quotes = "Quotes";
    public const string Quote = "Quote";

    public const string SearchCustomers = "Search customers";
    public const string SearchSuppliers = "Search suppliers";
    public const string SearchProducts = "Search products and services";
    public const string SearchQuotes = "Search quotes";

    public const string SortTitle = "Sort by";
    public const string SortName = "Name";
    public const string SortBalance = "Balance owed";
    public const string SortRecent = "Recent activity";
    public const string SortSpending = "Spending this year";

    public const string ChipOwesYou = "Owes you";
    public const string ChipOverdue = "Overdue";
    public const string ChipContractors = "Contractors";
    public const string ChipProducts = "Products";
    public const string ChipServices = "Services";
    public const string ChipLowStock = "Low stock";
    public const string Clear = "Clear";

    public const string FirstSyncTitle = "Your books are on their way";
    public const string FirstSyncMessage = "Keep Argo Books open on your computer for a moment.";
    public const string FilteredTitle = "Nothing matches these filters";
    public const string FilteredMessage = "Try a different search, or clear the filters to see everything.";
    public const string ClearFilters = "Clear filters";
    public const string ClearSearch = "Clear search";

    public const string NoCustomersTitle = "No customers yet";
    public const string NoCustomersMessage = "Customers you add on your computer show up here. A new invoice can add one too.";
    public const string NoSuppliersTitle = "No suppliers yet";
    public const string NoSuppliersMessage = "Suppliers you add on your computer show up here, with what you spend with each.";
    public const string NoProductsTitle = "No products or services yet";
    public const string NoProductsMessage = "Products and services you add on your computer show up here, with prices and stock.";
    public const string NoQuotesTitle = "No quotes yet";
    public const string NoQuotesMessage = "Quotes you make on your computer show up here, with where each one stands.";

    public const string NewInvoice = "New invoice";
    public const string EditOnComputer = "Edit this on your computer.";
    public const string MadeOnPhone = "Made on this phone";
    public const string RatePending = "rate pending";

    public const string OwesYou = "Owes you";
    public const string NothingOwed = "Nothing owed right now";
    public const string SpentThisYear = "Spent this year";
    public const string SoldThisYear = "Sold this year";
    public const string BoughtThisYear = "Bought this year";

    public const string SectionContact = "Contact";
    public const string SectionDetails = "Details";
    public const string SectionInvoices = "Invoices";
    public const string SectionPayments = "Payments";
    public const string SectionSales = "Recent sales";
    public const string SectionExpenses = "Recent expenses";
    public const string SectionNotes = "Notes";
    public const string SectionStock = "Stock";
    public const string SectionThisYear = "This year";
    public const string SectionActivity = "Recent activity";
    public const string SectionItems = "Items";
    public const string SectionHistory = "History";
    public const string SectionCustomer = "Customer";
    public const string SectionDescription = "Description";

    public const string Call = "Call";
    public const string Text = "Text";
    public const string Email = "Email";
    public const string Directions = "Directions";
    public const string Website = "Website";
    public const string ContactPerson = "Contact person";

    public const string Subtotal = "Subtotal";
    public const string Tax = "Tax";
    public const string Total = "Total";

    public const string MissingCustomerTitle = "This customer isn't in your books";
    public const string MissingSupplierTitle = "This supplier isn't in your books";
    public const string MissingProductTitle = "This item isn't in your books";
    public const string MissingQuoteTitle = "This quote isn't in your books";
    public const string MissingMessage = "It may have been removed or merged on your computer.";

    public const string StoreUrl = "https://play.google.com/store/apps/details?id=com.argorobots.argobooks";
    public const string PairRoute = "settings/pair";

    public static string? First(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    /// <summary>Subtitle parts joined the house way, "Office supplies · Dec 21", skipping empty ones.</summary>
    public static string? Join(IEnumerable<string?> parts)
    {
        var text = string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
        return text.Length == 0 ? null : text;
    }

    public static string Count(int count, string one, string many) =>
        count == 1 ? $"1 {one}" : $"{count:N0} {many}";

    /// <summary>"Dec 15" this year, "Dec 15, 2025" before it.</summary>
    public static string Day(DateOnly date, DateOnly today) => DateText.Short(date, today);

    /// <summary>A quote or invoice number without the "#" the computer puts in front of some.</summary>
    public static string Number(string number) => number.TrimStart('#').Trim();

    /// <summary>An amount in another currency, such as "1,250.00 USD", so it is never read as the company's own.</summary>
    public static string Foreign(decimal amount, string currencyCode, int decimals = 2)
    {
        if (DisplaySettings.Current.HideAmounts)
            return Money.HiddenText;
        var text = Money.Format(amount, MoneyStyle.Exact, MoneyDirection.None, new CurrencyInfo(currencyCode, string.Empty, decimals));
        return $"{text} {currencyCode}";
    }

    /// <summary>The pill for an invoice's status as the computer words it: red only for Overdue.</summary>
    public static (string Text, PillKind Kind, Geometry? Icon) InvoicePill(string status, string statusLabel) => status switch
    {
        "Overdue" => (statusLabel, PillKind.Critical, Icons.WarningOutline),
        "Paid" => (statusLabel, PillKind.Success, null),
        "Partial" or "PartiallyRefunded" => (statusLabel, PillKind.Partial, null),
        "Sent" or "Viewed" or "Refunded" => (statusLabel, PillKind.Info, null),
        "Pending" => (statusLabel, PillKind.Warning, null),
        _ => (statusLabel, PillKind.Neutral, null)
    };

    /// <summary>The pill for a quote: Accepted and Converted are done, Sent waits, Expired needs a look, the rest are quiet.</summary>
    public static (string Text, PillKind Kind, Geometry? Icon) QuotePill(string status, string statusLabel, bool isExpired)
    {
        if (isExpired)
            return (statusLabel, PillKind.Warning, Icons.Schedule);
        return status switch
        {
            "Accepted" or "Converted" => (statusLabel, PillKind.Success, null),
            "Sent" => (statusLabel, PillKind.Info, null),
            _ => (statusLabel, PillKind.Neutral, null)
        };
    }
}
