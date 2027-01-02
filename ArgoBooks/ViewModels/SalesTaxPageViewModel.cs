using System.Collections.ObjectModel;
using ArgoBooks.Controls;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Sales Tax page, which lists each registration's filing periods with what they owe,
/// and the returns filed for them (docs/Calculations.md §17).
/// </summary>
public partial class SalesTaxPageViewModel : SortablePageViewModelBase
{
    private readonly SalesTaxRulesService _rules;
    private readonly Func<DateTime> _today;

    #region Statistics

    [ObservableProperty]
    private string _owedNow = "$0";

    [ObservableProperty]
    private string _owedNowDetail = string.Empty;

    [ObservableProperty]
    private string _nextDue = "-";

    [ObservableProperty]
    private string _nextDueDetail = string.Empty;

    [ObservableProperty]
    private string _thisPeriodSoFar = "$0";

    [ObservableProperty]
    private string _thisPeriodName = string.Empty;

    [ObservableProperty]
    private string _paidThisYear = "$0";

    [ObservableProperty]
    private string _paidThisYearDetail = string.Empty;

    #endregion

    #region Notes

    /// <summary>Shown above the list when Argo Books has no rules file for the company's own country.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHomeNote))]
    private string _homeNote = string.Empty;

    public bool HasHomeNote => HomeNote.Length > 0;

    /// <summary>Shown when the company's country taxes by state and no state is set, so no registration, due date or sale code can be worked out.</summary>
    [ObservableProperty]
    private bool _needsState;

    /// <summary>A Philippine company's line about Argo Books as its BIR-registered CAS, with what to do next.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBirBanner))]
    private string _birBanner = string.Empty;

    public bool HasBirBanner => BirBanner.Length > 0;

    /// <summary>Places the business sells to without a registration, for this year so far.</summary>
    public ObservableCollection<SalesTaxUnregisteredRow> UnregisteredPlaces { get; } = [];

    [ObservableProperty]
    private bool _hasUnregistered;

    public string UnregisteredTitle => "Sales to places where you aren't registered".Translate();

    #endregion

    public SalesTaxTableColumnWidths ColumnWidths => App.SalesTaxColumnWidths;

    #region Periods

    private readonly List<SalesTaxGroup> _groups = [];

    /// <summary>One group per registration, in the order the page shows them, each with all its periods.</summary>
    public IReadOnlyList<SalesTaxGroup> Groups => _groups;

    /// <summary>The periods on the current page of the list.</summary>
    public BatchObservableCollection<SalesTaxPeriodRow> Periods { get; } = [];

    /// <summary>What the list shows: each group's heading followed by its periods on the current page.</summary>
    public BatchObservableCollection<object> Items { get; } = [];

    #endregion

    protected override void OnSortOrPageChanged() => ShowPage();

    public SalesTaxPageViewModel() : this(null, null)
    {
    }

    public SalesTaxPageViewModel(SalesTaxRulesService? rules, Func<DateTime>? today = null)
    {
        _rules = rules ?? SalesTaxRulesService.Shared;
        _today = today ?? (() => DateTime.Today);
        SortColumn = "Period";
        SortDirection = SortDirection.Descending;
        Opened();

        // Statuses move on with the date and with changes made on other pages, so it reloads each time it is opened.
        EnableDeferredUndoRefresh(p => p == PageNames.SalesTax, LoadPeriods, onNavigatedHere: Opened);

        if (App.SalesTaxModalsViewModel != null)
            App.SalesTaxModalsViewModel.FilingChanged += OnFilingChanged;
        CurrencyService.CurrencyChanged += OnFilingChanged;
        DateFormatService.DateFormatChanged += OnFilingChanged;
    }

    public override void Cleanup()
    {
        base.Cleanup();
        if (App.SalesTaxModalsViewModel != null)
            App.SalesTaxModalsViewModel.FilingChanged -= OnFilingChanged;
        CurrencyService.CurrencyChanged -= OnFilingChanged;
        DateFormatService.DateFormatChanged -= OnFilingChanged;
    }

    private void OnFilingChanged(object? sender, EventArgs e) => LoadPeriods();

    /// <summary>Reads the periods again after the books changed somewhere other than this page, such as a phone sync.</summary>
    public void Reload() => LoadPeriods();

    private void Opened()
    {
        // A corrected rules file on the server reaches the owner without a new release of the app.
        if (App.CompanyManager?.CompanyData is { } data)
            SalesTaxRulesUpdateService.CheckForUpdates(data, App.ErrorLogger);
        LoadPeriods();
    }

    private void LoadPeriods()
    {
        _groups.Clear();
        UnregisteredPlaces.Clear();
        HasUnregistered = false;
        HomeNote = string.Empty;
        NeedsState = false;
        BirBanner = string.Empty;
        var data = App.CompanyManager?.CompanyData;
        if (data == null)
        {
            Periods.Clear();
            Items.Clear();
            return;
        }

        var today = _today();
        var homeCountry = data.Settings.Company.Country;
        if (!string.IsNullOrWhiteSpace(homeCountry) && !_rules.IsChecked(homeCountry))
            HomeNote = UncheckedNote(Countries.Find(homeCountry)?.Name ?? homeCountry.Trim());
        else if (RegistrationSuggestions.UncheckedRegion(data.Settings.Company, _rules) is { } region)
            HomeNote = UncheckedNote(RegionCodes.NameOf(homeCountry, region));
        NeedsState = RegistrationSuggestions.MissingRegion(data.Settings.Company, _rules);
        BirBanner = BirBannerFor(data, today);

        var registrations = SalesTaxRegistrations.Of(data);
        if (registrations.Count == 0)
        {
            _groups.Add(CompanyWideGroup(data, today));
        }
        else
        {
            var taker = SalesTaxReturns.WithoutPartsTaker(data, _rules);
            var homeCode = _rules.For(homeCountry)?.Country ?? Countries.Find(homeCountry)?.Code;
            foreach (var reg in registrations.Where(r => r.IsHome).Concat(registrations.Where(r => !r.IsHome)))
                _groups.Add(RegistrationGroup(data, reg, registrations, taker, homeCode, today));
        }

        foreach (var place in UnregisteredSales.ByPlace(data, today.Year, _rules, today))
            UnregisteredPlaces.Add(new SalesTaxUnregisteredRow(place));
        HasUnregistered = UnregisteredPlaces.Count > 0;

        UpdateStatistics(data, today);
        ShowPage();
    }

    private static string UncheckedNote(string country) =>
        "Argo Books hasn't checked {0}'s rules. Confirm this amount before you file.".TranslateFormat(country);

    /// <summary>The company's sales tax as one return, for a company with no registrations, counted and shown in the display currency as before registrations existed.</summary>
    private SalesTaxGroup CompanyWideGroup(CompanyData data, DateTime today)
    {
        var standIn = SalesTaxPeriods.CompanyWide(data, data.Settings.Company.SalesTaxFrequency ?? SalesTaxFrequency.Quarterly, _rules);
        var group = new SalesTaxGroup(standIn, string.Empty, string.Empty, string.Empty, showHeader: false);
        var currency = CurrencyService.CurrentCurrencyCode;
        foreach (var row in SalesTaxPeriods.Rows(data, standIn, today, _rules))
        {
            // An amount whose rate isn't in yet counts as 0 and marks the period waiting, never as its USD figure.
            var books = SalesTaxPeriodBooks.CompanyWide(data, row.Period, currency);
            var rateMissing = books.RateMissing;
            var now = new SalesTaxRowAmounts(books.Collected, books.Refunded, books.ClaimedBack, 0m, books.Owed);

            SalesTaxRowAmounts? filed = null;
            if (row.Filing is { } filing)
            {
                decimal Display(decimal amount) => DisplayCurrency.FromNative(amount, filing.Currency, currency, filing.PaidDate.Date) ?? 0m;
                filed = new SalesTaxRowAmounts(Display(filing.Collected), Display(filing.Refunded), Display(filing.ClaimedBack), 0m,
                    Display(filing.Collected) - Display(filing.Refunded) - Display(filing.ClaimedBack));
            }

            group.Rows.Add(new SalesTaxPeriodRow(group, row, currency, now, [], filed, [], now.Owed, today, rateMissing || row.Pending, string.Empty));
        }
        return group;
    }

    private SalesTaxGroup RegistrationGroup(CompanyData data, TaxRegistration reg, IReadOnlyList<TaxRegistration> registrations,
        Func<string?, SupplyPlace?, TaxRegistration?> taker, string? homeCode, DateTime today)
    {
        var currency = SalesTaxRegistrations.CurrencyOf(data, reg, _rules);
        var method = SchemeName(reg);
        var details = string.Join(" · ", new[]
        {
            method ?? "Regular method".Translate(),
            SalesTaxReturns.UsesCashBasis(reg, _rules) ? "Cash basis".Translate() : null,
            TaxRegistrationText.Frequency(reg.Frequency),
            currency
        }.OfType<string>());
        // The note above the list already covers the home country, so a group repeats it only for another country.
        var note = !_rules.IsChecked(reg.Country) && !string.Equals(reg.Country, homeCode, StringComparison.OrdinalIgnoreCase)
            ? UncheckedNote(TaxRegistrationText.CountryName(reg.Country, _rules))
            : string.Empty;
        var group = new SalesTaxGroup(reg, TaxRegistrationText.AgencyName(reg, _rules), details, note, showHeader: true);
        var singapore = SingaporeReturns.Applies(reg) ? SingaporeReturns.Plan(data, reg, _rules) : null;

        foreach (var row in SalesTaxPeriods.Rows(data, reg, today, _rules))
        {
            var carried = singapore != null && row.Filing == null ? singapore.CarriedInto(row.Period) : [];
            var (now, nowParts, missing) = Books(data, reg, row.Period, currency, taker, carried);
            // Box 8 of the GST F5 is what a Singapore period owes, so the row, the card and the form can never disagree.
            if (singapore != null && row.Filing == null)
            {
                now = now with
                {
                    Owed = SingaporeReturns.Form(data, reg, row.Period, _rules, singapore).Result,
                    Corrections = carried.Select(c => CorrectionLine(currency, c, c.Net)).ToList()
                };
            }
            SalesTaxRowAmounts? filed = null;
            List<SalesTaxPartLine> filedParts = [];
            var nowForFiling = now.Owed;
            var sharedWith = string.Empty;
            SingaporeFiledCheck? check = null;

            if (row.Filing is { } filing)
            {
                decimal Native(decimal amount) => DisplayCurrency.FromNative(amount, filing.Currency, currency, filing.PaidDate.Date) ?? 0m;
                filed = new SalesTaxRowAmounts(Native(filing.Collected), Native(filing.Refunded), Native(filing.ClaimedBack),
                    Native(filing.Parts.Sum(p => p.ReverseCharge)), Native(filing.Amount));
                filedParts = FiledLines(reg, filing, currency, Native);

                // A return filed for several registrations reported their sum, so the books are compared with all of them.
                var filedFor = SalesTaxPeriods.RegistrationsOf(data, filing) ?? registrations.ToList();
                if (filedFor.Count > 1)
                {
                    nowForFiling = filedFor.Sum(r => ReferenceEquals(r, reg) ? now.Owed : Books(data, r, row.Period, currency, taker).Amounts.Owed);
                    sharedWith = "Filed as one return with {0}".TranslateFormat(string.Join(", ",
                        filedFor.Where(r => !ReferenceEquals(r, reg)).Select(r => TaxRegistrationText.AgencyName(r, _rules))));
                }
                else if (singapore?.For(filing) is { } filedCheck)
                {
                    check = filedCheck;
                    nowForFiling = filed.Owed + filedCheck.Correction.NetError;
                }
            }

            group.Rows.Add(new SalesTaxPeriodRow(group, row, currency, now, nowParts, filed, filedParts, nowForFiling, today,
                missing || row.Pending, sharedWith, check));
        }
        return group;
    }

    /// <summary>The filing method's name for a registration on a simplified scheme, or null on the regular method.</summary>
    private string? SchemeName(TaxRegistration reg) =>
        reg.IsOss ? null : _rules.For(reg.Country)?.FilingMethods.FirstOrDefault(m => m.Id == reg.FilingMethodId)?.Name;

    private string PartName(TaxRegistration reg, string agencyId, string name) =>
        reg.IsOss && SalesTaxRegistrations.CountryOf(agencyId) is { } country
            ? $"{TaxRegistrationText.CountryName(country, _rules)} {name}"
            : name;

    /// <summary>What the registration's period owes in its books now, part by part, with tax on records that have no parts added to it.</summary>
    private (SalesTaxRowAmounts Amounts, List<SalesTaxPartLine> Parts, bool Missing) Books(CompanyData data, TaxRegistration reg,
        SalesTaxPeriods.Period period, string currency, Func<string?, SupplyPlace?, TaxRegistration?> taker,
        IReadOnlyList<FiledCorrection>? carried = null)
    {
        var books = SalesTaxPeriodBooks.For(data, reg, period, currency, taker, _rules);
        var returns = books.Returns!;
        var loose = books.WithoutParts!;
        var amounts = new SalesTaxRowAmounts(books.Collected, books.Refunded, books.ClaimedBack, books.ReverseCharge, books.Owed)
        {
            SchemeName = returns.Scheme != null ? SchemeName(reg) : null,
            SchemeOwed = returns.Scheme is { } owedUnder ? owedUnder.Remittance - owedUnder.Credit : null,
            Interest = returns.Interest,
            Advance = returns.Advance,
            Reversed = returns.Parts.Sum(p => p.Reversed)
        };

        var parts = returns.Parts.Select(p => PartLine(reg, currency, p.AgencyId, p.Name, p.Collected, p.Refunded, p.ClaimedBack, p.ReverseCharge,
            returns.Scheme != null)).ToList();
        if (amounts.SchemeOwed is { } schemeOwed)
            parts.Add(SchemeLine(amounts.SchemeName, currency, schemeOwed));
        if (amounts.Reversed != 0)
            parts.Add(ReversedLine(currency, amounts.Reversed));
        parts.AddRange(returns.Surcharges.Select(s => SurchargeLine(s.Name, currency, s.Amount)));
        if (!loose.IsEmpty)
            parts.Add(WithoutPartsLine(currency, loose.Collected, loose.Refunded, loose.ClaimedBack));
        parts.AddRange((carried ?? []).Select(c => CorrectionLine(currency, c, c.Net)));

        return (amounts, parts.Count > 1 ? parts : [], books.RateMissing);
    }

    private static SalesTaxPartLine CorrectionLine(string currency, FiledCorrection correction, decimal owed) =>
        new("Correction to the GST F5 for {0}".TranslateFormat(SalesTaxFormModalViewModel.PeriodText(new SalesTaxPeriods.Period(correction.PeriodStart, correction.PeriodEnd, null))),
            currency, null, null, null, null, owed);

    /// <summary>A filed return's lines, which add up to what it owed: its parts, what the scheme set the sales to owe, and tax on records without parts.</summary>
    private List<SalesTaxPartLine> FiledLines(TaxRegistration reg, SalesTaxFiling filing, string currency, Func<decimal, decimal> native)
    {
        if (filing.Parts.Count == 0 && filing.Corrections is not { Count: > 0 }) return [];

        var scheme = reg.IsOss ? null : _rules.For(reg.Country)?.FilingMethods.FirstOrDefault(m => m.Id == filing.FilingMethodId) is
            { Kind: not FilingMethodKind.Regular } method ? method : null;
        var lines = filing.Parts.Select(p => PartLine(reg, currency, p.AgencyId, p.Name, native(p.Collected), native(p.Refunded), native(p.ClaimedBack),
            native(p.ReverseCharge), scheme != null)).ToList();

        // The return's totals include records without parts, which no part carries.
        decimal looseCollected = filing.Collected - filing.Parts.Sum(p => p.Collected);
        decimal looseRefunded = filing.Refunded - filing.Parts.Sum(p => p.Refunded);
        decimal looseClaimedBack = filing.ClaimedBack - filing.Parts.Sum(p => p.ClaimedBack);
        decimal looseNet = looseCollected - looseRefunded - looseClaimedBack;
        List<FiledSurcharge> surcharges = filing.Surcharges ?? [];

        decimal reversed = filing.Parts.Sum(p => p.Reversed);
        if (scheme != null)
        {
            decimal partsOwed = filing.Parts.Sum(p => p.ReverseCharge - p.ClaimedBack + p.Reversed);
            lines.Add(SchemeLine(scheme.Name, currency, native(filing.Amount - partsOwed - looseNet - surcharges.Sum(s => s.Amount))));
        }
        if (reversed != 0)
            lines.Add(ReversedLine(currency, native(reversed)));
        lines.AddRange(surcharges.Select(s => SurchargeLine(s.Name, currency, native(s.Amount))));
        if (looseCollected != 0 || looseRefunded != 0 || looseClaimedBack != 0)
            lines.Add(WithoutPartsLine(currency, native(looseCollected), native(looseRefunded), native(looseClaimedBack)));
        lines.AddRange((filing.Corrections ?? []).Select(c => CorrectionLine(currency, c, native(c.Net))));

        return lines.Count > 1 ? lines : [];
    }

    // A scheme sets what the sales owe, so a part adds only its reverse charge less what it claims back.
    private SalesTaxPartLine PartLine(TaxRegistration reg, string currency, string agencyId, string name, decimal collected, decimal refunded,
        decimal claimedBack, decimal reverseCharge, bool underScheme) =>
        new(PartName(reg, agencyId, name), currency, collected, refunded, claimedBack, reverseCharge,
            underScheme ? reverseCharge - claimedBack : collected + reverseCharge - refunded - claimedBack);

    private static SalesTaxPartLine SchemeLine(string? schemeName, string currency, decimal owed) =>
        new(schemeName is { Length: > 0 } ? "Owed on sales under the {0}".TranslateFormat(schemeName) : "Owed on sales under the scheme".Translate(),
            currency, null, null, null, null, owed);

    private static SalesTaxPartLine SurchargeLine(string name, string currency, decimal owed) =>
        new(name, currency, null, null, null, null, owed);

    private static SalesTaxPartLine ReversedLine(string currency, decimal owed) =>
        new("Claimed tax repaid on lost goods".Translate(), currency, null, null, null, null, owed);

    private static SalesTaxPartLine WithoutPartsLine(string currency, decimal collected, decimal refunded, decimal claimedBack) =>
        new("Tax without a tax code".Translate(), currency, collected, refunded, claimedBack, 0m, collected - refunded - claimedBack);

    private void UpdateStatistics(CompanyData data, DateTime today)
    {
        var display = CurrencyService.CurrentCurrencyCode;
        // A total with an amount whose rate isn't in yet shows as pending rather than leaving that amount out.
        decimal? Total(IEnumerable<(SalesTaxPeriodRow Row, decimal Amount)> amounts)
        {
            decimal total = 0m;
            foreach (var (row, amount) in amounts)
            {
                if (row.IsWaitingForRate || DisplayCurrency.FromNative(amount, row.Currency, display, row.Period.End) is not { } shown)
                    return null;
                total += shown;
            }
            return total;
        }
        // A refund shows as its size, with the card's note saying it is a refund, as the rows do.
        static string Shown(decimal? total) => total is { } t ? CurrencyService.Format(Math.Abs(t)) : CurrencyService.PendingMarker;

        var rows = _groups.SelectMany(g => g.Rows).ToList();
        var waiting = rows.Where(p => p.Status is "Due" or "Overdue").ToList();
        // A return filed for several registrations shows in each of their groups, but its change is owed once.
        // A GST F5 error already sits in the later return that carries it, and one needing a GST F7 is settled on the F7, so neither adds here.
        var changed = rows.Where(p => p.HasChanged && !p.NeedsF7 && !p.IsCarried).DistinctBy(p => p.Filing!.Id).ToList();
        var f7s = rows.Count(p => p.NeedsF7);
        var owed = Total(waiting.Select(p => (p, p.Amounts.Owed)).Concat(changed.Select(p => (p, p.ChangedBy))));
        OwedNow = Shown(owed);
        var detail = owed < 0
            ? waiting.Count switch
            {
                0 => "Refund due from changes to filed periods".Translate(),
                1 => "Refund due, 1 period to file".Translate(),
                _ => "Refund due, {0} periods to file".TranslateFormat(waiting.Count)
            }
            : waiting.Count switch
            {
                0 when changed.Count > 0 => "From changes to filed periods".Translate(),
                0 when f7s > 0 => string.Empty,
                0 => "Nothing to file".Translate(),
                1 => "1 period to file".Translate(),
                _ => "{0} periods to file".TranslateFormat(waiting.Count)
            };
        OwedNowDetail = (detail.Length > 0, f7s) switch
        {
            (_, 0) => detail,
            (true, 1) => "{0}, and a GST F7".TranslateFormat(detail),
            (true, _) => "{0}, and {1} GST F7s".TranslateFormat(detail, f7s),
            (false, 1) => "A GST F7 to file".Translate(),
            (false, _) => "{0} GST F7s to file".TranslateFormat(f7s)
        };

        var next = waiting.Where(p => p.Period.DueDate != null).OrderBy(p => p.Period.DueDate).FirstOrDefault()
                   ?? rows.Where(p => p.Status == "Open" && p.Period.DueDate != null).OrderBy(p => p.Period.DueDate).FirstOrDefault();
        var payment = rows.Where(p => p.HasPayments && p.Status is "Open" or "Due" or "Overdue")
            .SelectMany(p => p.Period.Payments.Where(m => m.Due >= today).Select(m => (Row: p, Payment: m)))
            .OrderBy(x => x.Payment.Due)
            .FirstOrDefault();
        if (payment.Row != null && (next?.Period.DueDate is not { } returnDue || payment.Payment.Due < returnDue))
        {
            NextDue = DateFormatService.Format(payment.Payment.Due);
            var days = (payment.Payment.Due - today).Days;
            NextDueDetail = days == 0
                ? "Payment due today".Translate()
                : "In {0} days, the payment for {1}".TranslateFormat(days, payment.Payment.Month.ToString("MMMM yyyy"));
        }
        else if (next?.Period.DueDate is { } nextDue)
        {
            NextDue = DateFormatService.Format(nextDue);
            var days = (nextDue - today).Days;
            NextDueDetail = days < 0
                ? "Overdue by {0} days".TranslateFormat(-days)
                : days == 0 ? "Due today".Translate() : "In {0} days, for {1}".TranslateFormat(days, next.FullName);
        }
        else
        {
            NextDue = "-";
            NextDueDetail = string.Empty;
        }

        var open = rows.Where(p => p.Status == "Open").ToList();
        var soFar = Total(open.Select(p => (p, p.Amounts.Owed)));
        ThisPeriodSoFar = Shown(soFar);
        var openNames = open.Select(p => p.PeriodName).Distinct().ToList();
        var openName = openNames.Count switch
        {
            0 => string.Empty,
            1 => openNames[0],
            _ => "{0} open periods".TranslateFormat(open.Count)
        };
        ThisPeriodName = soFar < 0 ? "Refund so far, {0}".TranslateFormat(openName) : openName;

        var settled = data.SalesTaxFilings
            .Where(f => f.PaidDate.Year == today.Year)
            .Select(f => DisplayCurrency.FromNative(f.Amount, f.Currency, display, f.PaidDate.Date) ?? 0m)
            .ToList();
        PaidThisYear = CurrencyService.Format(settled.Where(a => a > 0).Sum());
        var refunded = -settled.Where(a => a < 0).Sum();
        PaidThisYearDetail = refunded > 0 ? "{0} refunded to you".TranslateFormat(CurrencyService.Format(refunded)) : string.Empty;
    }

    private void ShowPage()
    {
        var keys = new Dictionary<string, Func<SalesTaxPeriodRow, object?>>
        {
            ["Period"] = p => p.Period.Start,
            ["Collected"] = p => p.Amounts.Collected,
            ["Refunded"] = p => p.Amounts.Refunded,
            ["ClaimedBack"] = p => p.Amounts.ClaimedBack,
            ["ReverseCharge"] = p => p.Amounts.ReverseCharge,
            ["Net"] = p => p.Amounts.Owed,
            ["Due"] = p => p.Period.DueDate,
            ["Status"] = p => p.Status
        };
        // Sorting reorders the periods within each registration, so a group's periods stay together under its heading.
        var sorted = _groups.SelectMany(g => g.Rows.ApplySort(SortColumn, SortDirection, keys, p => p.Period.Start)).ToList();
        var shown = Paginate(sorted, "period");
        Periods.ReplaceAll(shown);

        var items = new List<object>();
        SalesTaxGroup? last = null;
        foreach (var row in shown)
        {
            if (row.Group != last && row.Group.ShowHeader)
                items.Add(row.Group);
            last = row.Group;
            items.Add(row);
        }
        Items.ReplaceAll(items);
    }

    [RelayCommand]
    private void AddState() => App.OpenEditCompanyModal();

    [RelayCommand]
    private void OpenBir() => App.SalesTaxModalsViewModel?.Bir.Open();

    private static string BirBannerFor(CompanyData data, DateTime today)
    {
        if (!Core.Services.Philippines.BirPack.IsOn(data))
            return string.Empty;
        var ph = data.Settings.Company.Philippines;
        if (ph?.Cas?.AcNumber is not { Length: > 0 } ac)
            return "Register Argo Books with the BIR as your computerized accounting system before you issue invoices or keep books in it.".Translate();

        int year = today.Year - 1;
        var booksDue = Core.Services.DueDates.PhBirDueDates.BooksDue(year);
        var next = ph.RegisteredBooks.All(b => b.Year != year) && today <= booksDue
            ? "register your {0} books through ORUS by {1}.".TranslateFormat(year, booksDue.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture))
            : "your books and reports are ready to print.".Translate();
        return "Argo Books is your BIR-registered CAS, certificate {0}. Next: {1}".TranslateFormat(ac, next);
    }

    [RelayCommand]
    private void SeeForm(SalesTaxPeriodRow? row)
    {
        if (row != null && App.CompanyManager?.CompanyData is { } data)
            App.SalesTaxModalsViewModel?.FormModal.Open(data, row.Registration, row.Period, row.CanFile ? row.FileTip : null, row.Filing);
    }

    [RelayCommand]
    private void FilePeriod(SalesTaxPeriodRow? row)
    {
        if (row != null)
            App.SalesTaxModalsViewModel?.OpenFileModal(row);
    }

    [RelayCommand]
    private void UndoFiling(SalesTaxPeriodRow? row)
    {
        if (row?.Filing != null)
            App.SalesTaxModalsViewModel?.RemoveFiling(row.Filing);
    }

    [RelayCommand]
    private void UnlockFiling(SalesTaxPeriodRow? row)
    {
        if (row?.Filing != null)
            App.SalesTaxModalsViewModel?.Unlock(row.Filing);
    }

    [RelayCommand]
    private void LockFiling(SalesTaxPeriodRow? row)
    {
        if (row?.Filing != null)
            App.SalesTaxModalsViewModel?.Lock(row.Filing);
    }
}

/// <summary>What a period shows on the Sales Tax page, in the currency its registration files in. A negative owed figure is a refund due.</summary>
public sealed record SalesTaxRowAmounts(decimal Collected, decimal Refunded, decimal ClaimedBack, decimal ReverseCharge, decimal Owed)
{
    /// <summary>The simplified scheme the sales owe under, for a registration on one.</summary>
    public string? SchemeName { get; init; }

    /// <summary>What the scheme sets the period's sales to owe, less its credit.</summary>
    public decimal? SchemeOwed { get; init; }

    /// <summary>Interest the agency adds, included in what is owed.</summary>
    public decimal Interest { get; init; }

    /// <summary>A payment on account already taken off what is owed.</summary>
    public decimal Advance { get; init; }

    /// <summary>Tax claimed on bought goods later lost that the agency takes back, included in what is owed.</summary>
    public decimal Reversed { get; init; }

    /// <summary>The errors of earlier GST F5s this period's return puts right, included in what is owed.</summary>
    public IReadOnlyList<SalesTaxPartLine> Corrections { get; init; } = [];
}

/// <summary>One registration's heading on the Sales Tax page: the agency, its filing method and currency, and a note when Argo Books hasn't checked its country.</summary>
public sealed class SalesTaxGroup(TaxRegistration registration, string agencyName, string details, string note, bool showHeader)
{
    public TaxRegistration Registration { get; } = registration;

    public string AgencyName { get; } = agencyName;

    public string Details { get; } = details;

    public string Note { get; } = note;

    public bool HasNote => Note.Length > 0;

    /// <summary>False for the one company-wide return of a company with no registrations, which needs no heading.</summary>
    public bool ShowHeader { get; } = showHeader;

    public List<SalesTaxPeriodRow> Rows { get; } = [];
}

/// <summary>One tax part's line under a period, or the line for a scheme or for records without a tax code; a blank amount doesn't apply to it.</summary>
public sealed class SalesTaxPartLine(string name, string currency, decimal? collected, decimal? refunded, decimal? claimedBack, decimal? reverseCharge, decimal? owed)
{
    private static string Format(string currency, decimal? amount) =>
        amount is { } value ? CurrencyInfo.GetByCode(currency).Format(value) : string.Empty;

    public string Name { get; } = name;

    public string CollectedFormatted { get; } = Format(currency, collected);

    public string RefundedFormatted { get; } = Format(currency, refunded);

    public string ClaimedBackFormatted { get; } = Format(currency, claimedBack);

    public string ReverseChargeFormatted { get; } = Format(currency, reverseCharge);

    public decimal? Owed { get; } = owed;

    public string OwedFormatted { get; } = Format(currency, owed);
}

/// <summary>A place the business sells to without a registration, with its sales toward the threshold.</summary>
public sealed class SalesTaxUnregisteredRow(UnregisteredPlace place)
{
    public string Country { get; } = place.Country;

    public string Name { get; } = place.Name;

    public string TotalText { get; } = place.Pending
        ? CurrencyService.PendingMarker
        : CurrencyInfo.GetByCode(place.Currency).Format(place.Total);

    public string ThresholdText { get; } = place.ThresholdText ?? string.Empty;

    public bool HasThreshold => ThresholdText.Length > 0;

    /// <summary>The tax already collected there for an agency the business isn't registered with, which it still has to pay over.</summary>
    public string TaxText { get; } = place.Tax == 0
        ? string.Empty
        : "{0} tax collected".TranslateFormat(CurrencyInfo.GetByCode(place.Currency).Format(place.Tax));

    public bool HasTax => TaxText.Length > 0;
}

/// <summary>
/// One filing period on the Sales Tax page. A filed period shows what its return reported, and how much
/// the books for it have changed since, which the next return has to put right.
/// </summary>
public class SalesTaxPeriodRow
{
    public SalesTaxPeriodRow(SalesTaxGroup group, SalesTaxPeriods.Row row, string currency, SalesTaxRowAmounts now, IReadOnlyList<SalesTaxPartLine> nowParts,
        SalesTaxRowAmounts? filed, IReadOnlyList<SalesTaxPartLine> filedParts, decimal nowForFiling, DateTime today, bool waitingForRate, string sharedWith,
        SingaporeFiledCheck? singapore = null)
    {
        Group = group;
        Period = row.Period;
        Frequency = row.Frequency;
        Filing = row.Filing;
        Currency = currency;
        Now = now;
        IsWaitingForRate = waitingForRate;
        SharedWith = sharedWith;
        Singapore = singapore;
        _nowForFiling = nowForFiling;

        if (filed != null)
        {
            Amounts = filed;
            Parts = filedParts;
            Status = "Filed";
        }
        else
        {
            // A period with nothing to pay can still have a nil return recorded, but it isn't chased as overdue.
            Amounts = now;
            Parts = nowParts;
            Status = Period.End >= today ? "Open"
                : now.Owed == 0 && !waitingForRate ? "Nothing to pay"
                : Period.DueDate < today ? "Overdue"
                : "Due";
        }
    }

    private readonly decimal _nowForFiling;

    public SalesTaxGroup Group { get; }

    public TaxRegistration Registration => Group.Registration;

    /// <summary>True for the company-wide return of a company with no registrations.</summary>
    public bool IsCompanyWide => string.IsNullOrEmpty(Registration.Id);

    /// <summary>Whether something in the period is waiting for its exchange rate, so what it owes isn't known yet.</summary>
    public bool IsWaitingForRate { get; }

    public SalesTaxPeriods.Period Period { get; }

    public SalesTaxFrequency Frequency { get; }

    public SalesTaxFiling? Filing { get; }

    /// <summary>The currency the row's amounts are in: the one its registration files in.</summary>
    public string Currency { get; }

    /// <summary>What the period's books show now.</summary>
    public SalesTaxRowAmounts Now { get; }

    /// <summary>What the row shows: the return as filed, or the books as they are for a period not filed yet.</summary>
    public SalesTaxRowAmounts Amounts { get; }

    /// <summary>Each tax part's amounts when the period has more than one line to show.</summary>
    public IReadOnlyList<SalesTaxPartLine> Parts { get; }

    public bool HasParts => Parts.Count > 0;

    public string Status { get; }

    /// <summary>The other registrations a return filed for several of them covered, or empty.</summary>
    public string SharedWith { get; }

    public bool IsShared => SharedWith.Length > 0;

    private string Format(decimal amount) => CurrencyInfo.GetByCode(Currency).Format(amount);

    /// <summary>How much more the filed period owes than its return paid, from sales or purchases changed since.</summary>
    public decimal ChangedBy => Filing == null || IsWaitingForRate ? 0m : Math.Round(_nowForFiling - Amounts.Owed, 2);

    /// <summary>For a filed GST F5, how it stands against the books and where its error is put right.</summary>
    public SingaporeFiledCheck? Singapore { get; }

    /// <summary>True for a filed GST F5 whose error needs a GST F7, which is paid or refunded apart from the next return.</summary>
    public bool NeedsF7 => Singapore?.Correction.NeedsF7 == true && !IsWaitingForRate;

    /// <summary>True for a filed GST F5 whose error is already in a later return's amount.</summary>
    public bool IsCarried => Singapore?.IsCarried == true && !IsWaitingForRate;

    public bool HasChanged => ChangedBy != 0 || NeedsF7 || IsCarried;

    /// <summary>A Singapore row's longer wording wraps under the amount; every other country keeps its one-line badge.</summary>
    public bool ShowsChangedWrapped => HasChanged && Singapore != null;

    public bool ShowsChangedInline => HasChanged && Singapore == null;

    public string ChangedHint => Singapore is { } check ? SingaporeHint(check) : ChangedBy > 0
        ? "The books for this period now owe {0} more than this return paid. Add it to your next return.".TranslateFormat(Format(ChangedBy))
        : "The books for this period now owe {0} less than this return paid. Take it off your next return.".TranslateFormat(Format(-ChangedBy));

    private string SingaporeHint(SingaporeFiledCheck check)
    {
        string difference = Format(Math.Abs(ChangedBy));
        string into = check.Into is { } period ? SalesTaxFormModalViewModel.PeriodText(period) : string.Empty;
        return check.Correction.Reason switch
        {
            SingaporeF7Reason.NetOverLimit =>
                "The books for this period now differ from this return by {0}. That is more than S$3,000, so IRAS asks for a GST F7. Click See the form to prepare it.".TranslateFormat(difference),
            SingaporeF7Reason.PeriodsTogetherOverLimit =>
                "The books for this period now differ from this return by {0}. With the other returns your next GST F5 would correct, that is more than S$3,000, so IRAS asks for a GST F7. Click See the form to prepare it.".TranslateFormat(difference),
            SingaporeF7Reason.OtherBoxesOverShare =>
                "The books for this period now move this return's other boxes by more than 5% of Box 4, so IRAS asks for a GST F7. Click See the form to prepare it.".Translate(),
            SingaporeF7Reason.PreRegistrationClaim =>
                "The books for this period now change the GST claimed from before you registered, so IRAS asks for a GST F7. Click See the form to prepare it.".Translate(),
            _ when check.Into == null => "The books for this period now differ from this return by {0}.".TranslateFormat(difference),
            _ when ChangedBy > 0 => "The books for this period now owe {0} more than this return paid. It goes in your GST F5 for {1}.".TranslateFormat(difference, into),
            _ when ChangedBy < 0 => "The books for this period now owe {0} less than this return paid. It comes off your GST F5 for {1}.".TranslateFormat(difference, into),
            _ => "The books for this period now differ from this return's boxes. The change goes in your GST F5 for {0}.".TranslateFormat(into)
        };
    }

    public string PeriodName => SalesTaxPeriods.NameOf(Period, Frequency);

    /// <summary>The period with its agency, as the statistics and the filing form name it.</summary>
    public string FullName => Group.ShowHeader ? $"{Group.AgencyName} {PeriodName}" : PeriodName;

    public string DatesText => $"{DateFormatService.Format(Period.Start)} - {DateFormatService.Format(Period.End)}";

    public string CollectedFormatted => Format(Amounts.Collected);

    public string RefundedFormatted => Format(Amounts.Refunded);

    public string ClaimedBackFormatted => Format(Amounts.ClaimedBack);

    public string ReverseChargeFormatted => Format(Amounts.ReverseCharge);

    public string OwedFormatted => IsWaitingForRate && Filing == null ? CurrencyService.PendingMarker : Format(Math.Abs(Amounts.Owed));

    public string WaitingHint => IsWaitingForRate && Filing == null
        ? "Some of this period's amounts are waiting for their exchange rate, so it can be filed once they convert.".Translate()
        : string.Empty;

    /// <summary>A period whose purchases carried more tax than its sales is owed a refund, or was refunded once filed.</summary>
    public bool IsRefundDue => Amounts.Owed < 0;

    public string RefundLabel => Filing == null ? "Refund due".Translate() : "Refunded".Translate();

    public string DueFormatted => Period.DueDate is { } due ? DateFormatService.Format(due) : string.Empty;

    /// <summary>True for an unfiled period whose months are each paid ahead of the return.</summary>
    public bool HasPayments => Filing == null && Period.Payments.Count > 0;

    public string PaymentsHint => HasPayments
        ? "Pay each month's tax ahead of the return: {0}".TranslateFormat(string.Join(", ",
            Period.Payments.Select(p => "{0} by {1}".TranslateFormat(p.Month.ToString("MMMM yyyy"), DateFormatService.Format(p.Due)))))
        : string.Empty;

    public bool CanFile => Status is "Due" or "Overdue" && !IsWaitingForRate;

    /// <summary>Whether the period can be shown on the government's own return, which the app has for Canada, Australia and New Zealand.</summary>
    public bool HasForm => !IsCompanyWide && SalesTaxFormModalViewModel.HasForm(Registration);

    public string FileTip => IsRefundDue ? "File and claim refund".Translate() : "File and pay".Translate();

    public bool IsFiled => Filing != null;

    public bool IsLocked => Filing is { Unlocked: false };

    public bool IsUnlocked => Filing is { Unlocked: true };

    public string FiledHint => Filing is { } filing
        ? string.IsNullOrWhiteSpace(filing.ConfirmationNumber)
            ? "Filed on {0}".TranslateFormat(DateFormatService.Format(filing.PaidDate))
            : "Filed on {0}, confirmation {1}".TranslateFormat(DateFormatService.Format(filing.PaidDate), filing.ConfirmationNumber)
        : string.Empty;
}
