using System.Windows.Input;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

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
    private void UseNew()
    {
        NameMessage = string.IsNullOrWhiteSpace(NewName) ? "Add the customer's name." : null;
        EmailMessage = NewEmail.Trim().Length > 0 && !InvoiceLook.LooksLikeEmail(NewEmail)
            ? "Check the email address. It needs an @ and a domain, like name@example.com."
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
                items.Add(new PickerHeader("Recent"));
                items.AddRange(recent.Select(Row));
            }
            items.Add(new PickerHeader("All customers"));
            items.AddRange(customers.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(Row));
            EmptyText = customers.Count == 0 ? "No customers yet. Add one with New customer." : null;
        }
        else
        {
            var found = customers
                .Where(c => Has(c.Name, query) || Has(c.CompanyName, query) || Has(c.Email, query) || Has(c.Phone, query))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            items.AddRange(found.Select(Row));
            EmptyText = found.Count == 0 ? $"No customers match \u201C{query}\u201D. Add them with New customer." : null;
        }
        Items = items;
    }

    private PickerRow Row(SnapCustomer customer)
    {
        var detail = !string.IsNullOrWhiteSpace(customer.CompanyName) && customer.CompanyName != customer.Name ? customer.CompanyName : customer.Email ?? customer.Phone;
        var owed = customer.Balance > 0 ? Money.Display(customer.Balance) : null;
        return new PickerRow(customer.Name, detail, owed, owed is null ? null : "owed", new RelayCommand(() => _pick(new CustomerChoice(customer, null))), customer.Name);
    }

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
            return (last, "Last sold at " + Money.Display(last));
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
            items.Add(new PickerHeader("Products and services"));
        foreach (var product in products)
        {
            var (price, hint) = PriceOf(product);
            var detail = string.Join(" \u00B7 ", new[] { product.Sku, product.CategoryName }.Where(s => !string.IsNullOrWhiteSpace(s)));
            items.Add(new PickerRow(product.Name, detail.Length == 0 ? null : detail,
                price > 0 ? Money.Display(price) : "No set price",
                hint is null ? null : "last sold",
                new RelayCommand(() => _pick(new ProductChoice(product, price, hint)))));
        }
        Items = items;
        EmptyText = products.Count == 0
            ? query.Length == 0 ? "No products yet. Add a custom item instead." : $"Nothing matches \u201C{query}\u201D. Add it as a custom item."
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
        UnitPrice = line.UnitPrice;
        PriceHint = line.PriceHint;
    }

    public bool IsNew { get; }

    public CurrencyInfo Currency { get; }

    public string SaveText => IsNew ? "Add to invoice" : "Save item";

    public string? PriceHint { get; }

    public bool HasPriceHint => PriceHint is not null;

    [ObservableProperty]
    public partial string Description { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuantityText), nameof(LineTotalText), nameof(CanDecrease))]
    public partial decimal Quantity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LineTotalText))]
    public partial decimal UnitPrice { get; set; }

    [ObservableProperty]
    public partial string? DescriptionMessage { get; private set; }

    public string QuantityText => Quantity == decimal.Truncate(Quantity) ? Quantity.ToString("0", System.Globalization.CultureInfo.CurrentCulture) : Quantity.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);

    public bool CanDecrease => Quantity > 1;

    public string LineTotalText => "Line total " + Money.Display(Math.Round(Quantity * UnitPrice, Currency.DecimalPlaces, MidpointRounding.AwayFromZero), currency: Currency);

    partial void OnDescriptionChanged(string value) => DescriptionMessage = null;

    [RelayCommand]
    private void Increase() => Quantity = decimal.Truncate(Quantity) + 1;

    [RelayCommand]
    private void Decrease()
    {
        if (Quantity > 1)
            Quantity = Math.Max(1, decimal.Ceiling(Quantity) - 1);
    }

    [RelayCommand]
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(Description))
        {
            DescriptionMessage = "Add a description, such as what you did or sold.";
            return;
        }
        _done(new LineEditResult(_start with { Description = Description.Trim(), Quantity = Quantity, UnitPrice = Math.Max(0, UnitPrice) }, false));
    }

    [RelayCommand]
    private void Remove() => _done(new LineEditResult(null, true));
}

/// <summary>One day in the date sheet's month grid.</summary>
public sealed record CalendarDay(DateOnly Date, string Text, bool InMonth, bool IsSelected, bool IsToday, bool IsEnabled, ICommand Command);

/// <summary>The date sheet: a month at a time, Sunday first, with later days shut when only past days make sense.</summary>
public sealed partial class DatePickerViewModel : ObservableObject
{
    private readonly Action<DateOnly> _pick;
    private readonly DateOnly? _latest;
    private readonly DateOnly _today;

    public DatePickerViewModel(DateOnly selected, DateOnly? latest, DateOnly today, Action<DateOnly> pick)
    {
        Selected = selected;
        _latest = latest;
        _today = today;
        _pick = pick;
        Month = new DateOnly(selected.Year, selected.Month, 1);
    }

    public DateOnly Selected { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MonthText), nameof(Days), nameof(CanGoForward))]
    public partial DateOnly Month { get; private set; }

    public string MonthText => DateText.Month(Month);

    public IReadOnlyList<string> WeekDays { get; } = ["S", "M", "T", "W", "T", "F", "S"];

    public bool CanGoForward => _latest is not { } latest || Month.AddMonths(1) <= latest;

    public IReadOnlyList<CalendarDay> Days
    {
        get
        {
            var start = Month.AddDays(-(int)Month.DayOfWeek);
            return Enumerable.Range(0, 42)
                .Select(i => start.AddDays(i))
                .Select(d => new CalendarDay(d, d.Day.ToString(System.Globalization.CultureInfo.CurrentCulture), d.Month == Month.Month, d == Selected,
                    d == _today, _latest is not { } latest || d <= latest, new RelayCommand(() => _pick(d))))
                .ToList();
        }
    }

    [RelayCommand]
    private void Previous() => Month = Month.AddMonths(-1);

    [RelayCommand]
    private void Next()
    {
        if (CanGoForward)
            Month = Month.AddMonths(1);
    }

    [RelayCommand]
    private void Today() => _pick(_today);
}

/// <summary>One choice in the option sheet.</summary>
public sealed record OptionRow(string Label, bool IsSelected, ICommand Command);

/// <summary>A short message with a confirm and a cancel button.</summary>
public sealed record ConfirmModel(string Message, string ConfirmText, bool Destructive, ICommand Confirm, ICommand Cancel)
{
    public bool IsPrimary => !Destructive;
}
