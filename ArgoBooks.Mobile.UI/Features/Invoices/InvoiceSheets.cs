using System.Globalization;
using System.Windows.Input;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

/// <summary>A small heading inside a picker list, such as "Recent" or "All customers".</summary>
public sealed record PickerHeader(string Title);

/// <summary>One choice in a picker sheet.</summary>
public sealed record PickerRow(string Title, string? Detail, string? Trailing, string? TrailingNote, ICommand Command, string? AvatarName = null)
{
    public bool HasAvatar => AvatarName is not null;
}

/// <summary>The customer picker: search, the customers of recent invoices, everyone else, and a quick new customer.</summary>
public sealed partial class CustomerPickerViewModel : ObservableObject
{
    private readonly PhoneSnapshot _books;
    private readonly Action<CustomerChoice> _pick;

    public CustomerPickerViewModel(PhoneSnapshot books, Action<CustomerChoice> pick)
    {
        _books = books;
        _pick = pick;
        Rebuild();
    }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<object> Items { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsAddingNew { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNameMatch), nameof(UseMatchText), nameof(MatchDetail), nameof(UseNewText))]
    public partial string NewName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewEmail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewPhone { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? NameMessage { get; private set; }

    [ObservableProperty]
    public partial string? EmailMessage { get; private set; }

    [ObservableProperty]
    public partial string? EmptyText { get; private set; }

    public bool IsPicking => !IsAddingNew;

    /// <summary>The customer already in the books with the name typed for a new one, so the invoice can go to them rather than to a copy.</summary>
    public SnapCustomer? NameMatch
    {
        get
        {
            var name = NewName.Trim();
            return name.Length == 0
                ? null
                : _books.Lists.Customers
                    .Where(c => !string.Equals(c.Status, "Archived", StringComparison.OrdinalIgnoreCase))
                    .FirstOrDefault(c => string.Equals(c.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool HasNameMatch => NameMatch is not null;

    public string UseMatchText => NameMatch is { } match ? "Use the existing {0}".TranslateFormat(match.Name.Trim()) : string.Empty;

    public string? MatchDetail => NameMatch is { } match ? ContactLine(match) ?? "Already in your customers".Translate() : null;

    public string UseNewText => HasNameMatch ? "Add as new".Translate() : "Use this customer".Translate();

    partial void OnSearchTextChanged(string value) => Rebuild();

    partial void OnIsAddingNewChanged(bool value) => OnPropertyChanged(nameof(IsPicking));

    partial void OnNewNameChanged(string value) => NameMessage = null;

    partial void OnNewEmailChanged(string value) => EmailMessage = null;

    [RelayCommand]
    private void StartNew()
    {
        // A search that found nobody is most likely the new customer's name.
        if (NewName.Length == 0 && SearchText.Trim().Length > 0 && !SearchText.Contains('@'))
            NewName = SearchText.Trim();
        IsAddingNew = true;
    }

    [RelayCommand]
    private void CancelNew() => IsAddingNew = false;

    [RelayCommand]
    private void UseMatch()
    {
        if (NameMatch is { } match)
            _pick(new CustomerChoice(match, null));
    }

    [RelayCommand]
    private void UseNew()
    {
        NameMessage = string.IsNullOrWhiteSpace(NewName) ? "Add the customer's name.".Translate() : null;
        EmailMessage = NewEmail.Trim().Length > 0 && !InvoiceLook.LooksLikeEmail(NewEmail)
            ? "Check the email address. It needs an @ and a domain, like name@example.com.".Translate()
            : null;
        if (NameMessage is not null || EmailMessage is not null)
            return;
        _pick(new CustomerChoice(null, new PhoneNewCustomer
        {
            Name = NewName.Trim(),
            Email = NewEmail.Trim().Length == 0 ? null : NewEmail.Trim(),
            Phone = NewPhone.Trim().Length == 0 ? null : NewPhone.Trim()
        }));
    }

    private void Rebuild()
    {
        var query = SearchText.Trim();
        var customers = _books.Lists.Customers
            .Where(c => !string.Equals(c.Status, "Archived", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var items = new List<object>();
        if (query.Length == 0)
        {
            var recentIds = _books.Lists.Invoices
                .Where(i => !i.Pending)
                .OrderByDescending(i => i.IssueDate)
                .Select(i => i.CustomerId)
                .Distinct()
                .Take(5)
                .ToList();
            var recent = recentIds.Select(id => customers.FirstOrDefault(c => c.Id == id)).OfType<SnapCustomer>().ToList();
            if (recent.Count > 0)
            {
                items.Add(new PickerHeader("Recent".Translate()));
                items.AddRange(recent.Select(Row));
            }
            items.Add(new PickerHeader("All customers".Translate()));
            items.AddRange(customers.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(Row));
            EmptyText = customers.Count == 0 ? "No customers yet. Add one with New customer.".Translate() : null;
        }
        else
        {
            var found = customers
                .Where(c => Has(c.Name, query) || Has(c.CompanyName, query) || Has(c.Email, query) || Has(c.Phone, query))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            items.AddRange(found.Select(Row));
            EmptyText = found.Count == 0 ? "No customers match \u201C{0}\u201D. Add them with New customer.".TranslateFormat(query) : null;
        }
        Items = items;
    }

    private PickerRow Row(SnapCustomer customer)
    {
        var detail = ContactLine(customer);
        var owed = customer.Balance > 0 ? Money.Display(customer.Balance) : null;
        return new PickerRow(customer.Name, detail, owed, owed is null ? null : "owed".Translate(), new RelayCommand(() => _pick(new CustomerChoice(customer, null))), customer.Name);
    }

    private static string? ContactLine(SnapCustomer customer) =>
        !string.IsNullOrWhiteSpace(customer.CompanyName) && customer.CompanyName != customer.Name ? customer.CompanyName : customer.Email ?? customer.Phone;

    private static bool Has(string? text, string query) => text?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>The product picker: what the company sells, with the price each starts at, plus a custom line.</summary>
public sealed partial class ProductPickerViewModel : ObservableObject
{
    private readonly PhoneSnapshot _books;
    private readonly Action<ProductChoice> _pick;
    private readonly Dictionary<string, decimal> _lastPrices;

    public ProductPickerViewModel(PhoneSnapshot books, Action<ProductChoice> pick)
    {
        _books = books;
        _pick = pick;
        _lastPrices = InvoiceLook.LastPrices(books);
        Rebuild();
    }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<object> Items { get; private set; } = [];

    [ObservableProperty]
    public partial string? EmptyText { get; private set; }

    partial void OnSearchTextChanged(string value) => Rebuild();

    [RelayCommand]
    private void Custom() => _pick(new ProductChoice(null, 0m));

    /// <summary>The price a product starts at: its own price, else what it last sold for.</summary>
    public (decimal Price, string? Hint) PriceOf(SnapProduct product)
    {
        if (product.UnitPrice > 0)
            return (product.UnitPrice, null);
        if (_lastPrices.TryGetValue(product.Id, out var last))
            return (last, "Last sold at {0}".TranslateFormat(Money.Display(last)));
        return (0m, null);
    }

    private void Rebuild()
    {
        var query = SearchText.Trim();
        var products = _books.Lists.Products
            .Where(p => !string.Equals(p.Type, "Expense", StringComparison.OrdinalIgnoreCase))
            .Where(p => !string.Equals(p.Status, "Inactive", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(p.Status, "Archived", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(p.Status, "Discontinued", StringComparison.OrdinalIgnoreCase))
            .Where(p => query.Length == 0 || Has(p.Name, query) || Has(p.Sku, query) || Has(p.CategoryName, query))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var items = new List<object>();
        if (products.Count > 0 && query.Length == 0)
            items.Add(new PickerHeader("Products and services".Translate()));
        foreach (var product in products)
        {
            var (price, hint) = PriceOf(product);
            var detail = string.Join(" \u00B7 ", new[] { product.Sku, product.CategoryName }.Where(s => !string.IsNullOrWhiteSpace(s)));
            items.Add(new PickerRow(product.Name, detail.Length == 0 ? null : detail,
                price > 0 ? Money.Display(price) : "No set price".Translate(),
                hint is null ? null : "last sold".Translate(),
                new RelayCommand(() => _pick(new ProductChoice(product, price, hint)))));
        }
        Items = items;
        EmptyText = products.Count == 0
            ? query.Length == 0 ? "No products yet. Add a custom item instead.".Translate() : "Nothing matches \u201C{0}\u201D. Add it as a custom item.".TranslateFormat(query)
            : null;
    }

    private static bool Has(string? text, string query) => text?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>The line sheet: description, quantity and price for one line.</summary>
public sealed partial class LineEditorViewModel : ObservableObject
{
    private readonly Action<LineEditResult> _done;
    private readonly LineEdit _start;

    public LineEditorViewModel(LineEdit line, bool isNew, CurrencyInfo currency, Action<LineEditResult> done)
    {
        _start = line;
        _done = done;
        IsNew = isNew;
        Currency = currency;
        Description = line.Description;
        Quantity = line.Quantity <= 0 ? 1 : line.Quantity;
        QuantityInput = QuantityText;
        UnitPrice = line.UnitPrice;
        PriceHint = line.PriceHint;
    }

    public bool IsNew { get; }

    public CurrencyInfo Currency { get; }

    public string SaveText => IsNew ? "Add to invoice".Translate() : "Save item".Translate();

    public string? PriceHint { get; }

    public bool HasPriceHint => PriceHint is not null;

    [ObservableProperty]
    public partial string Description { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuantityText), nameof(LineTotalText), nameof(CanDecrease))]
    public partial decimal Quantity { get; set; }

    /// <summary>The quantity as typed in its box, which may hold up to two decimals, such as 1.5 hours.</summary>
    [ObservableProperty]
    public partial string QuantityInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? QuantityMessage { get; private set; }

    public static string QuantityLabel => "Quantity".Translate() + Capture.Strings.RequiredMark;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LineTotalText))]
    public partial decimal UnitPrice { get; set; }

    [ObservableProperty]
    public partial string? DescriptionMessage { get; private set; }

    public string QuantityText => Quantity.ToString("0.##", CultureInfo.CurrentCulture);

    public bool CanDecrease => Quantity > 1;

    public string LineTotalText => "Line total {0}".TranslateFormat(Money.Display(Math.Round(Quantity * UnitPrice, Currency.DecimalPlaces, MidpointRounding.AwayFromZero), currency: Currency));

    partial void OnDescriptionChanged(string value) => DescriptionMessage = null;

    partial void OnQuantityInputChanged(string value)
    {
        var (quantity, message) = ReadQuantity(value);
        QuantityMessage = message;
        if (quantity is { } typed && typed != Quantity)
            Quantity = typed;
    }

    /// <summary>A typed quantity above zero with at most two decimals, or the words that say what to fix.</summary>
    public static (decimal? Quantity, string? Message) ReadQuantity(string? text)
    {
        const NumberStyles style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            return (null, "Enter a quantity.".Translate());
        if (!decimal.TryParse(trimmed, style, CultureInfo.CurrentCulture, out var quantity)
            && !decimal.TryParse(trimmed, style, CultureInfo.InvariantCulture, out quantity))
            return (null, "Enter a number, such as 2 or 1.5.".Translate());
        if (quantity <= 0)
            return (null, "Enter a quantity above zero.".Translate());
        if (decimal.Round(quantity, 2) != quantity)
            return (null, "Use up to 2 decimal places.".Translate());
        return (quantity, null);
    }

    [RelayCommand]
    private void Increase() => Step(Quantity + 1);

    [RelayCommand]
    private void Decrease()
    {
        if (Quantity > 1)
            Step(Quantity - 1);
    }

    private void Step(decimal quantity)
    {
        Quantity = quantity;
        QuantityInput = QuantityText;
    }

    [RelayCommand]
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(Description))
        {
            DescriptionMessage = "Add a description, such as what you did or sold.".Translate();
            return;
        }
        if (QuantityMessage is not null)
            return;
        _done(new LineEditResult(_start with { Description = Description.Trim(), Quantity = Quantity, UnitPrice = Math.Max(0, UnitPrice) }, false));
    }

    [RelayCommand]
    private void Remove() => _done(new LineEditResult(null, true));
}

