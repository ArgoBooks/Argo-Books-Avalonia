using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>Every word the customer, supplier, product and quote screens show, in one place for translation.</summary>
public static class ContactsText
{
    public static string Customers => "Customers".Translate();
    public static string Customer => "Customer".Translate();
    public static string Suppliers => "Suppliers".Translate();
    public static string Supplier => "Supplier".Translate();
    public static string Products => "Products and services".Translate();
    public static string Product => "Product".Translate();
    public static string Service => "Service".Translate();
    public static string Quotes => "Quotes".Translate();
    public static string Quote => "Quote".Translate();

    public static string SearchCustomers => "Search customers".Translate();
    public static string SearchSuppliers => "Search suppliers".Translate();
    public static string SearchProducts => "Search products and services".Translate();
    public static string SearchQuotes => "Search quotes".Translate();

    public static string SortTitle => "Sort by".Translate();
    public static string SortName => "Name".Translate();
    public static string SortBalance => "Balance owed".Translate();
    public static string SortRecent => "Recent activity".Translate();
    public static string SortSpending => "Spending this year".Translate();

    public static string ChipOwesYou => "Owes you".Translate();
    public static string ChipOverdue => "Overdue".Translate();
    public static string ChipContractors => "Contractors".Translate();
    public static string ChipProducts => "Products".Translate();
    public static string ChipServices => "Services".Translate();
    public static string ChipLowStock => "Low stock".Translate();
    public static string Clear => "Clear".Translate();

    public static string FirstSyncTitle => "Your books are on their way".Translate();
    public static string FirstSyncMessage => "Keep Argo Books open on your computer for a moment.".Translate();
    public static string FilteredTitle => "Nothing matches these filters".Translate();
    public static string ClearFilters => "Clear filters".Translate();
    public static string ClearSearch => "Clear search".Translate();

    public static string NoCustomersTitle => "No customers yet".Translate();
    public static string NoCustomersMessage => "Customers show up here once you add them on your computer, or name someone new on an invoice or a sale from this phone.".Translate();
    public static string NoSuppliersTitle => "No suppliers yet".Translate();
    public static string NoSuppliersMessage => "Suppliers show up here, with what you spend with each, once you add them on your computer or name someone new on an expense from this phone.".Translate();
    public static string NoProductsTitle => "No products or services yet".Translate();
    public static string NoProductsMessage => "Products and services you add on your computer show up here, with prices and stock.".Translate();
    public static string NoQuotesTitle => "No quotes yet".Translate();
    public static string NoQuotesMessage => "Quotes you make on your computer show up here, with where each one stands.".Translate();

    public static string NewInvoice => "New invoice".Translate();
    public static string NewCustomer => "New customer".Translate();
    public static string NewSupplier => "New supplier".Translate();
    public static string EditOnComputer => "Edit this on your computer.".Translate();
    public static string MadeOnPhone => "Made on this phone".Translate();
    public static string RatePending => "rate pending".Translate();

    public static string OwesYou => "Owes you".Translate();
    public static string NothingOwed => "Nothing owed right now".Translate();
    public static string SpentThisYear => "Spent this year".Translate();
    public static string SoldThisYear => "Sold this year".Translate();
    public static string BoughtThisYear => "Bought this year".Translate();

    public static string SectionContact => "Contact".Translate();
    public static string SectionDetails => "Details".Translate();
    public static string SectionInvoices => "Invoices".Translate();
    public static string SectionPayments => "Payments".Translate();
    public static string SectionSales => "Recent sales".Translate();
    public static string SectionExpenses => "Recent expenses".Translate();
    public static string SectionNotes => "Notes".Translate();
    public static string SectionActivity => "Recent activity".Translate();
    public static string SectionItems => "Items".Translate();
    public static string SectionHistory => "History".Translate();
    public static string SectionCustomer => "Customer".Translate();
    public static string SectionDescription => "Description".Translate();

    public static string Call => "Call".Translate();
    public static string Text => "Text".Translate();
    public static string Email => "Email".Translate();
    public static string Directions => "Directions".Translate();
    public static string Website => "Website".Translate();
    public static string ContactPerson => "Contact person".Translate();

    public static string Subtotal => "Subtotal".Translate();
    public static string Tax => "Tax".Translate();
    public static string Total => "Total".Translate();

    public static string MissingCustomerTitle => "This customer isn't in your books".Translate();
    public static string MissingSupplierTitle => "This supplier isn't in your books".Translate();
    public static string MissingProductTitle => "This item isn't in your books".Translate();
    public static string MissingQuoteTitle => "This quote isn't in your books".Translate();
    public static string MissingMessage => "It may have been removed or merged on your computer.".Translate();

    public const string StoreUrl = "https://play.google.com/store/apps/details?id=com.argorobots.argobooks";
    public const string PairRoute = "settings/pair";

    public static string? First(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    /// <summary>Subtitle parts joined the house way, "Office supplies · Dec 21", skipping empty ones.</summary>
    public static string? Join(IEnumerable<string?> parts)
    {
        var text = string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
        return text.Length == 0 ? null : text;
    }

    /// <summary>"1 customer" or "12 customers", from the two texts already translated.</summary>
    public static string Count(int count, string one, string many) => StringExtensions.Plural(count, one, many);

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

    /// <summary>The computer's English word for a status, in the language the phone shows.</summary>
    public static string StatusText(string statusLabel) => statusLabel switch
    {
        "Active" => "Active".Translate(),
        "Inactive" => "Inactive".Translate(),
        "Archived" => "Archived".Translate(),
        "Draft" => "Draft".Translate(),
        "Pending" => "Pending".Translate(),
        "Sent" => "Sent".Translate(),
        "Viewed" => "Viewed".Translate(),
        "Partial" => "Partial".Translate(),
        "Paid" => "Paid".Translate(),
        "Overdue" => "Overdue".Translate(),
        "Cancelled" => "Cancelled".Translate(),
        "Refunded" => "Refunded".Translate(),
        "Partially Refunded" => "Partially Refunded".Translate(),
        "Written Off" => "Written Off".Translate(),
        "Accepted" => "Accepted".Translate(),
        "Declined" => "Declined".Translate(),
        "Converted" => "Converted".Translate(),
        "Expired" => "Expired".Translate(),
        _ => statusLabel.Translate()
    };

    /// <summary>The pill for an invoice's status as the computer words it: red only for Overdue.</summary>
    public static (string Text, PillKind Kind, Geometry? Icon) InvoicePill(string status, string statusLabel) => PillFor(status, StatusText(statusLabel));

    private static (string Text, PillKind Kind, Geometry? Icon) PillFor(string status, string statusLabel) => status switch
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
        statusLabel = StatusText(statusLabel);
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
