using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One account in the template's chart of accounts.</summary>
public sealed record TemplateAccountRow(string Number, string Name, string Icon, string KindText, string GrossText, bool Counts, bool LeftOut,
    string? Reason, string TaxCodeText)
{
    public bool IsSales => Counts || LeftOut;

    public bool HasReason => !string.IsNullOrEmpty(Reason);
}

public sealed record TemplateMenuRow(string Name, string Size, string Account, string Price, string PriceRule);

public sealed record TemplateTaxRow(string Name, List<string> Rates, string UsedFor, string Accounts);

public sealed record TemplateLayoutRow(string Title, string Adds, bool IsTotal, bool ShowShare);

public sealed record TemplateFeeRow(string Name, string Basis, string Rate, string Tax, string Account, string Purpose);

public sealed record TemplateLeftOutRow(string Name, string Reason);

/// <summary>The company template head office makes once and hands to every location: chart of accounts, menu, tax codes, report layout, and the fees with what counts as gross sales.</summary>
public partial class CompanyTemplateModalViewModel : ViewModelBase
{
    public const int AccountsTab = 0;
    public const int MenuTab = 1;
    public const int TaxCodesTab = 2;
    public const int LayoutTab = 3;
    public const int FeesTab = 4;

    public event EventHandler? HandOutRequested;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAccountsTab), nameof(IsMenuTab), nameof(IsTaxCodesTab), nameof(IsLayoutTab), nameof(IsFeesTab))]
    private int _selectedTab;

    public bool IsAccountsTab => SelectedTab == AccountsTab;
    public bool IsMenuTab => SelectedTab == MenuTab;
    public bool IsTaxCodesTab => SelectedTab == TaxCodesTab;
    public bool IsLayoutTab => SelectedTab == LayoutTab;
    public bool IsFeesTab => SelectedTab == FeesTab;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _systemName = string.Empty;

    [ObservableProperty]
    private string _accountsSummary = string.Empty;

    [ObservableProperty]
    private string _menuSummary = string.Empty;

    [ObservableProperty]
    private bool _refundsComeOff;

    [ObservableProperty]
    private bool _sendProfitAndLoss;

    [ObservableProperty]
    private bool _locationsMayAddBelow;

    [ObservableProperty]
    private string _reportDueDay = string.Empty;

    [ObservableProperty]
    private string _paymentDay = string.Empty;

    [ObservableProperty]
    private string _reportsEmail = string.Empty;

    [ObservableProperty]
    private string _headOfficeText = string.Empty;

    public List<TemplateAccountRow> Accounts { get; private set; } = [];

    public List<TemplateMenuRow> Menu { get; private set; } = [];

    public List<TemplateTaxRow> TaxCodes { get; private set; } = [];

    public List<TemplateLayoutRow> Layout { get; private set; } = [];

    public List<TemplateFeeRow> Fees { get; private set; } = [];

    public List<string> CountedAccounts { get; private set; } = [];

    public List<TemplateLeftOutRow> LeftOut { get; private set; } = [];

    public void Open(int tab = AccountsTab)
    {
        var data = App.CompanyManager?.CompanyData;
        if (FranchiseHubViewModel.BooksOf(data) is { } books)
        {
            IsHeadOffice = true;
            StartDraft(books.Template);
            Load(_draft!, ShownProvinces(books));
            var handedOut = books.Locations.Count(l => l.TemplateVersion == books.Template.Version);
            Subtitle = "{0} · version {1}, saved {2} · handed out to {3} of {4} locations".TranslateFormat(books.Template.SystemName,
                books.Template.Version, FranchiseText.Day(books.Template.UpdatedAt), handedOut, books.Locations.Count);
        }
        else if (FranchiseHubViewModel.LinkOf(data) is { } link)
        {
            IsHeadOffice = false;
            _draft = null;
            StopEditing();
            Load(link.Template, [link.Province]);
            Subtitle = "{0} · version {1} · set by {2}".TranslateFormat(link.Template.SystemName, link.Template.Version,
                link.Template.HeadOffice.LegalName);
        }
        else
            return;
        SelectedTab = tab;
        IsOpen = true;
    }

    /// <summary>Whether head office is looking, who may change the template; a location only reads it.</summary>
    [ObservableProperty]
    private bool _isHeadOffice;

    /// <summary>The provinces the tax code rates are shown for: every province with a location, or the location's own.</summary>
    public List<string> Provinces { get; private set; } = [];

    private void Load(FranchiseTemplate template, List<string> provinces)
    {
        SystemName = template.SystemName;
        Provinces = provinces.Select(FranchiseText.ProvinceName).ToList();

        string TaxName(string? key) => template.TaxCodes.FirstOrDefault(c => c.Key == key)?.Name ?? "-";
        Accounts = template.Accounts.Select(a => new TemplateAccountRow(a.Number, a.Name, a.Icon, KindName(a.Kind),
            a.Kind != FranchiseAccountKind.Sales ? "-" : a.CountsTowardGrossSales ? "Counts".Translate() : "Left out".Translate(),
            a.Kind == FranchiseAccountKind.Sales && a.CountsTowardGrossSales, a.Kind == FranchiseAccountKind.Sales && !a.CountsTowardGrossSales,
            a.LeftOutBecause, TaxName(a.TaxCode))).ToList();
        AccountsSummary = "{0} accounts: {1} sales, {2} cost of sales, {3} expenses".TranslateFormat(template.Accounts.Count,
            template.Accounts.Count(a => a.Kind == FranchiseAccountKind.Sales), template.Accounts.Count(a => a.Kind == FranchiseAccountKind.CostOfSales),
            template.Accounts.Count(a => a.Kind == FranchiseAccountKind.Expense));

        Menu = template.Menu.Select(m => new TemplateMenuRow(m.Name, m.Size ?? "-", AccountTitle(template, m.AccountNumber),
            m.Price is { } price ? FranchiseText.Money(price) : "Any amount".Translate(),
            m.PriceMayChange ? "Location".Translate() : "Head office".Translate())).ToList();
        MenuSummary = "{0} items. Locations start at these prices and may set their own, except where the price is fixed.".TranslateFormat(template.Menu.Count);

        TaxCodes = template.TaxCodes.Select(c => new TemplateTaxRow(c.Name, provinces.Select(p => RateText(c, p)).ToList(), c.UsedFor,
            Runs(template.Accounts.Where(a => a.TaxCode == c.Key).Select(a => a.Number).ToList()))).ToList();

        Layout = template.ReportLayout.Select(l => new TemplateLayoutRow(l.Title, AddsText(template, l), l.IsTotal, l.ShowShare)).ToList();

        Fees = template.Fees.Select(f => new TemplateFeeRow(f.Name,
            f.Basis == FeeBasis.PercentOfGrossSales ? "Share of gross sales".Translate() : "Same every month".Translate(),
            f.Basis == FeeBasis.PercentOfGrossSales ? FranchiseText.Percent(f.Rate) : FranchiseText.Money(f.Rate),
            f.SalesTaxApplies ? "GST or HST".Translate() : "None".Translate(), AccountTitle(template, f.AccountNumber), f.Purpose ?? string.Empty)).ToList();

        CountedAccounts = template.Accounts.Where(a => a.Kind == FranchiseAccountKind.Sales && a.CountsTowardGrossSales)
            .Select(a => $"{a.Number} {a.Name}").ToList();
        LeftOut = template.Accounts.Where(a => a.Kind == FranchiseAccountKind.Sales && !a.CountsTowardGrossSales)
            .Select(a => new TemplateLeftOutRow($"{a.Number} {a.Name}", a.LeftOutBecause ?? string.Empty))
            .Append(new TemplateLeftOutRow("Sales tax collected".Translate(), "It belongs to the government, so it never counts as a sale.".Translate()))
            .ToList();
        RefundsComeOff = template.RefundsComeOff;
        SendProfitAndLoss = template.SendProfitAndLoss;
        LocationsMayAddBelow = template.LocationsMayAddBelow;
        ReportDueDay = template.ReportDueDay.ToString(System.Globalization.CultureInfo.CurrentCulture);
        PaymentDay = template.PaymentDay.ToString(System.Globalization.CultureInfo.CurrentCulture);
        ReportsEmail = template.HeadOffice.ReportsEmail;
        HeadOfficeText = string.Join(", ", new[] { template.HeadOffice.LegalName }.Concat(template.HeadOffice.Address));

        OnPropertyChanged(nameof(Provinces));
        OnPropertyChanged(nameof(Accounts));
        OnPropertyChanged(nameof(Menu));
        OnPropertyChanged(nameof(TaxCodes));
        OnPropertyChanged(nameof(Layout));
        OnPropertyChanged(nameof(Fees));
        OnPropertyChanged(nameof(CountedAccounts));
        OnPropertyChanged(nameof(LeftOut));
    }

    public static string KindName(FranchiseAccountKind kind) => kind switch
    {
        FranchiseAccountKind.Sales => "Sales".Translate(),
        FranchiseAccountKind.CostOfSales => "Cost of sales".Translate(),
        _ => "Expense".Translate()
    };

    private static string AccountTitle(FranchiseTemplate template, string number) =>
        template.Account(number) is { } account ? $"{account.Number} {account.Name}" : number;

    private static string RateText(FranchiseTaxCode code, string province) =>
        code.Rates.TryGetValue(province, out var rate)
            ? rate == 0 ? "No tax".Translate() : $"{RoyaltyCalculator.TaxNameFor(province)} {FranchiseText.Percent(rate)}"
            : "-";

    private static string AddsText(FranchiseTemplate template, FranchiseReportLine line)
    {
        if (line.IsTotal)
            return string.Join(" ", line.TotalOf.Select((t, i) => t.StartsWith('-') ? "less {0}".TranslateFormat(t[1..]) : i == 0 ? t : "plus {0}".TranslateFormat(t)));
        if (line.Accounts.SequenceEqual([ReportLayoutFigures.Refunds]))
            return "Refunds to customers, taken off".Translate();
        var numbers = line.Accounts.Where(a => a != ReportLayoutFigures.Refunds).ToList();
        return numbers.Count switch
        {
            0 => "-",
            1 => AccountTitle(template, numbers[0]),
            _ => Runs(numbers)
        };
    }

    /// <summary>Account numbers with each unbroken run written as "first to last", such as "6210, 6220, 6510 to 6540".</summary>
    private static string Runs(List<string> numbers)
    {
        var parts = new List<string>();
        var start = 0;
        for (var i = 1; i <= numbers.Count; i++)
        {
            if (i < numbers.Count && int.TryParse(numbers[i], out var n) && int.TryParse(numbers[i - 1], out var p) && n - p == 10)
                continue;
            var run = i - start;
            if (run >= 3)
                parts.Add("{0} to {1}".TranslateFormat(numbers[start], numbers[i - 1]));
            else
                parts.AddRange(numbers.Skip(start).Take(run));
            start = i;
        }
        return parts.Count == 0 ? "-" : string.Join(", ", parts);
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Save()
    {
        if (SaveDraft())
            IsOpen = false;
    }

    [RelayCommand]
    private void HandOut()
    {
        if (SaveDraft())
            HandOutRequested?.Invoke(this, EventArgs.Empty);
    }
}
