using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A heading band on the GST Returns page: a month, a quarter or the annual returns.</summary>
public sealed record GstReturnGroupItem(string Title);

/// <summary>One return on the GST Returns page, in the words it is shown with and the actions it offers.</summary>
public sealed class GstReturnRowItem
{
    public GstReturnRowItem(GstReturnEntry entry, string currency, Func<string, bool> canOpen)
    {
        Entry = entry;
        var ret = entry.Return;
        string id = ret.Rule.Id;
        Return = ret.Rule.Name;
        What = GstReturnsPageViewModel.WhatOf(ret.Rule).Translate();
        Period = GstReturnsPageViewModel.PeriodText(ret);
        Due = DateFormatService.Format(ret.Due);
        Status = GstReturnsPageViewModel.StatusText(entry);
        Tone = GstReturnsPageViewModel.ToneOf(entry.Status);
        Amount = AmountText(entry, currency);
        Filed = entry.FiledOn is { } filedOn ? DateFormatService.Format(filedOn) : "";
        (Note, NoteTip, NoteIsWarning) = NoteOf(entry, currency);

        CanSee = !entry.IsStatement && canOpen("see:" + id);
        CanSeeChanges = entry.IsFiled && entry.ChangeCount > 0 && canOpen("changes:" + id);
        CanMatch = entry.IsStatement && canOpen("match");
        CanFileBySms = entry.CanFileBySms;
        CanMarkFiled = entry.CanMarkFiled;
        CanUndoFiling = entry.IsFiled;
    }

    public GstReturnEntry Entry { get; }

    public string Return { get; }

    public string What { get; }

    public string Period { get; }

    public string Due { get; }

    public string Status { get; }

    public IndiaTone Tone { get; }

    public string Amount { get; }

    public string Filed { get; }

    /// <summary>A line under the status, such as "1 change since filing" or the late fee so far.</summary>
    public string Note { get; }

    /// <summary>The note in full, shown on hover.</summary>
    public string NoteTip { get; }

    public bool HasNote => Note.Length > 0;

    public bool NoteIsWarning { get; }

    public bool NoteIsPlain => HasNote && !NoteIsWarning;

    public bool NoteIsWarningShown => HasNote && NoteIsWarning;

    public bool CanSee { get; }

    public bool CanSeeChanges { get; }

    public bool CanMatch { get; }

    public bool CanFileBySms { get; }

    public bool CanMarkFiled { get; }

    public bool CanUndoFiling { get; }

    private static string AmountText(GstReturnEntry entry, string currency)
    {
        var figures = entry.Figures;
        decimal? amount = entry.IsFiled && entry.FiledAmount is { } filed ? filed : figures.Amount;
        if (amount is not { } shown || (shown == 0 && figures.AmountKind != GstAmountKind.OnSales))
            return "";

        string money = GstReturnsPageViewModel.Whole(shown, currency);
        return figures.AmountKind switch
        {
            GstAmountKind.OnSales => "{0} on sales".TranslateFormat(money),
            GstAmountKind.ToPay => (entry.IsFiled ? "{0} paid" : "{0} to pay").TranslateFormat(money),
            GstAmountKind.Offered => "{0} offered".TranslateFormat(money),
            _ => ""
        };
    }

    private static (string Note, string Tip, bool Warning) NoteOf(GstReturnEntry entry, string currency)
    {
        if (entry.IsFiled && entry.ChangeCount > 0)
        {
            var changes = entry.ChangeCount == 1 ? "1 change since filing".Translate() : "{0} changes since filing".TranslateFormat(entry.ChangeCount);
            return (changes, changes, true);
        }

        var rule = entry.Return.Rule;
        if (entry.Status == GstReturnStatus.Overdue)
        {
            var interest = rule.InterestPercent is { } percent
                ? "Tax paid late adds {0}% a year interest.".TranslateFormat(percent.ToString("0.##", CultureInfo.CurrentCulture))
                : "";
            if (entry.LateFee is { } fee && fee > 0)
            {
                var band = rule.LateFee!;
                var perDay = band.FirstOrDefault(b => !b.Nil)?.PerDay ?? band[0].PerDay;
                var nilPerDay = band.FirstOrDefault(b => b.Nil)?.PerDay;
                var rate = nilPerDay is { } nil
                    ? "{0} a day, {1} for a nil return".TranslateFormat(GstReturnsPageViewModel.Whole(perDay, currency), GstReturnsPageViewModel.Whole(nil, currency))
                    : "{0} a day".TranslateFormat(GstReturnsPageViewModel.Whole(perDay, currency));
                var lateFee = "Late fee so far {0}".TranslateFormat(GstReturnsPageViewModel.Whole(fee, currency));
                var tip = $"{lateFee} ({rate}). {interest} {"The portal works out the exact amount.".Translate()}".Replace("  ", " ");
                return (lateFee, tip, true);
            }

            if (interest.Length > 0)
                return (interest, $"{interest} {"The portal works out the exact amount.".Translate()}", true);
        }

        if (entry.Status == GstReturnStatus.NeedsFixing && entry.Figures.Problems.Count > 0)
        {
            var problems = entry.Figures.Problems.Select(DueDatesModalViewModel.Show).ToList();
            return (problems[0], string.Join(Environment.NewLine, problems), true);
        }

        if (entry.Status == GstReturnStatus.NotFiled && rule.Optional)
        {
            var note = "Its invoices go on the quarter's GSTR-1.".Translate();
            return (note, note, false);
        }

        return ("", "", false);
    }
}

/// <summary>The GST Returns page, in the Sales Tax page's place for an Indian company: each return by period with its status, Mark as filed and nil returns by SMS.</summary>
public partial class GstReturnsPageViewModel : SortablePageViewModelBase
{
    private static readonly Dictionary<string, Action<GstReturnEntry?>> Openers = [];

    /// <summary>Raised when a GST return is marked filed or taken back, so the page reads its list again.</summary>
    public static event EventHandler? FilingsChanged;

    private readonly Func<CompanyData?> _data;
    private readonly Func<DateTime> _today;
    private readonly SalesTaxRulesService _rules;
    private readonly GstReturnBooks _books;
    private IReadOnlyList<DateTime> _yearStarts = [];
    private IReadOnlyList<TaxRegistration> _registrations = [];
    private bool _loading;
    private bool _reloadPosted;

    public GstReturnsPageViewModel() : this(() => App.CompanyManager?.CompanyData, () => DateTime.Today, SalesTaxRulesService.Shared, GstReturnBooks.Shared)
    {
        // Statuses move on with the date and with changes made on other pages, so it reloads each time it is opened.
        EnableDeferredUndoRefresh(p => p == PageNames.SalesTax, ReloadSoon, onNavigatedHere: Reload);
        CurrencyService.CurrencyChanged += OnChanged;
        DateFormatService.DateFormatChanged += OnChanged;

        var matching = new PurchaseMatchingViewModel(() => Registration);
        Matching = matching;
        RegisterOpener("match", entry =>
        {
            SelectedTab = 1;
            if (entry != null)
                matching.ShowPeriod(entry.Return.PeriodStart);
        });
        RegisterOpener("import", _ =>
        {
            if (App.ImportGstr2bModalViewModel is not { } import)
                return;
            import.AfterImport = statement =>
            {
                SelectedTab = 1;
                matching.ShowPeriod(statement.PeriodStart);
            };
            import.Open(IsMatchingTab ? matching.SelectedMonth : null);
        });
        CompositionReturnModalViewModel.RegisterOpeners();
        Gstr9ModalViewModel.RegisterOpeners();
        foreach (var id in new[] { Gstr1.ReturnId, Gstr1.IffId })
        {
            RegisterOpener("see:" + id, entry =>
            {
                if (entry != null)
                    App.Gstr1ModalViewModel?.Open(entry);
            });
            RegisterOpener("changes:" + id, entry =>
            {
                if (entry != null)
                    App.Gstr1ChangesModalViewModel?.Open(entry);
            });
        }

        RegisterOpener("see:" + Gstr3b.ReturnId, entry =>
        {
            if (entry != null)
                App.Gstr3bModalViewModel?.Open(entry);
        });
    }

    /// <param name="data">The books, which tests give directly.</param>
    /// <param name="today">The day the statuses are worked out for.</param>
    public GstReturnsPageViewModel(Func<CompanyData?> data, Func<DateTime> today, SalesTaxRulesService rules, GstReturnBooks books)
    {
        _data = data;
        _today = today;
        _rules = rules;
        _books = books;
        FilingsChanged += OnChanged;
        Reload();
    }

    public override void Cleanup()
    {
        base.Cleanup();
        FilingsChanged -= OnChanged;
        CurrencyService.CurrencyChanged -= OnChanged;
        DateFormatService.DateFormatChanged -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => ReloadSoon();

    /// <summary>Reloads once the change in hand is done, so a change that reports itself and then records its undo step rebuilds the page once.</summary>
    private void ReloadSoon()
    {
        // With no window on screen, as in tests and the sample screens, nothing may run a posted reload, so it reloads at once.
        if (App.DesktopMainWindow is not { IsVisible: true })
        {
            Reload();
            return;
        }

        if (_reloadPosted)
            return;
        _reloadPosted = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (_reloadPosted)
                Reload();
        });
    }

    protected override void OnSortOrPageChanged() => Reload();

    /// <summary>The page's name in the sidebar, which the sidebar translates when it shows it.</summary>
    public const string SidebarLabel = "GST Returns";

    /// <summary>True for a company whose Sales Tax page is the GST Returns page: one with a GST registration in India.</summary>
    public static bool AppliesTo(CompanyData? data) =>
        data != null && GstReturnList.RegistrationsOf(data).Any(r => r.IsHome);

    /// <summary>Sets what a button does: "see:gstr-1" opens a return's window, "changes:gstr-1" its changes after filing, "match" and "import" GSTR-2B; one nothing registers stays hidden.</summary>
    public static void RegisterOpener(string name, Action<GstReturnEntry?> open) => Openers[name] = open;

    /// <summary>Tells every open GST Returns page that a filing changed.</summary>
    public static void RaiseFilingsChanged() => FilingsChanged?.Invoke(null, EventArgs.Empty);

    internal static bool CanOpen(string name) => Openers.ContainsKey(name);

    #region Bound state

    public ObservableCollection<object> Rows { get; } = [];

    [ObservableProperty]
    private IReadOnlyList<string> _years = [];

    [ObservableProperty]
    private int _yearIndex;

    [ObservableProperty]
    private IReadOnlyList<string> _registrationNames = [];

    [ObservableProperty]
    private int _registrationIndex;

    public bool HasManyRegistrations => RegistrationNames.Count > 1;

    partial void OnRegistrationNamesChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasManyRegistrations));

    partial void OnYearIndexChanged(int value)
    {
        if (!_loading && value >= 0)
            Reload();
    }

    partial void OnRegistrationIndexChanged(int value)
    {
        if (!_loading && value >= 0)
            Reload();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTabs), nameof(ShowsCreditCards), nameof(IsReturnsTab), nameof(IsMatchingTab))]
    private bool _isComposition;

    [ObservableProperty]
    private string _owedNow = "";

    [ObservableProperty]
    private string _owedNowDetail = "";

    [ObservableProperty]
    private string _nextFilingDue = "";

    [ObservableProperty]
    private string _nextFilingDueDetail = "";

    [ObservableProperty]
    private string _thirdCardValue = "";

    [ObservableProperty]
    private string _thirdCardDetail = "";

    [ObservableProperty]
    private string _fourthCardValue = "";

    [ObservableProperty]
    private string _fourthCardDetail = "";

    /// <summary>True once GSTR-2B is imported somewhere, so the Purchases to check card has a count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCreditCards))]
    private bool _hasPurchasesToCheck;

    public bool ShowsCreditCards => !IsComposition && HasPurchasesToCheck;

    [ObservableProperty]
    private bool _hasRows;

    /// <summary>The purchase matching tab's view model, set once GSTR-2B matching is wired; the tab is hidden while it is null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTabs), nameof(IsReturnsTab), nameof(IsMatchingTab))]
    private object? _matching;

    public bool ShowsTabs => Matching != null && !IsComposition;

    partial void OnMatchingChanged(object? value) => (value as PurchaseMatchingViewModel)?.Reload();

    /// <summary>The registration whose returns are shown.</summary>
    public TaxRegistration? Registration => RegistrationIndex >= 0 && RegistrationIndex < _registrations.Count ? _registrations[RegistrationIndex] : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReturnsTab), nameof(IsMatchingTab))]
    private int _selectedTab;

    public bool IsReturnsTab => SelectedTab == 0 || !ShowsTabs;

    public bool IsMatchingTab => SelectedTab == 1 && ShowsTabs;

    public bool CanImportGstr2b => !IsComposition && CanOpen("import");

    #endregion

    /// <summary>Reads the returns again for the chosen registration and year.</summary>
    public void Reload()
    {
        _reloadPosted = false;
        Rows.Clear();
        var data = _data();
        var today = _today().Date;
        _registrations = data == null ? [] : GstReturnList.RegistrationsOf(data);
        _loading = true;
        var names = _registrations.Select(r => string.IsNullOrWhiteSpace(r.Number) ? r.Id : r.Number!).ToList();
        if (!names.SequenceEqual(RegistrationNames))
            RegistrationNames = names;
        if (RegistrationIndex < 0 || RegistrationIndex >= _registrations.Count)
            RegistrationIndex = 0;

        var yearStarts = data == null ? [] : GstReturnList.Years(data, today);
        var chosenYear = YearIndex >= 0 && YearIndex < _yearStarts.Count ? _yearStarts[YearIndex] : (DateTime?)null;
        _yearStarts = yearStarts;
        var yearNames = yearStarts.Select(IndiaFinancialYear.NameOf).ToList();
        if (!yearNames.SequenceEqual(Years))
            Years = yearNames;
        YearIndex = chosenYear is { } year && yearStarts.Contains(year) ? yearStarts.ToList().IndexOf(year) : 0;
        _loading = false;

        (Matching as PurchaseMatchingViewModel)?.Reload();
        if (data == null || _registrations.Count == 0 || _yearStarts.Count == 0)
        {
            HasRows = false;
            return;
        }

        var reg = _registrations[RegistrationIndex];
        IsComposition = string.Equals(reg.FilingMethodId, "composition", StringComparison.OrdinalIgnoreCase);
        OnPropertyChanged(nameof(CanImportGstr2b));
        var currency = data.Settings.Localization.Currency;

        // Each return is worked out once for the list and the cards together.
        var books = _books.Remembering();
        var entries = GstReturnList.For(data, reg, _yearStarts[YearIndex], today, _rules, books);
        foreach (var group in GstReturnList.Groups(entries, reg))
        {
            Rows.Add(new GstReturnGroupItem(GroupTitle(group)));
            foreach (var entry in group.Entries)
                Rows.Add(new GstReturnRowItem(entry, currency, CanOpen));
        }
        HasRows = Rows.Count > 0;

        FillCards(data, reg, today, currency, books);
    }

    private void FillCards(CompanyData data, TaxRegistration reg, DateTime today, string currency, GstReturnBooks books)
    {
        var toFile = GstReturnList.StillToFile(data, reg, today, _rules, books);

        // A quarter's GSTR-3B pays what its PMT-06 months didn't, so a month still to pay counts once, in the quarter.
        var owing = toFile.Where(e => e.Return.PeriodEnd < today && e.Figures.AmountKind == GstAmountKind.ToPay && e.Figures.Amount > 0).ToList();
        owing = owing.Where(e => e.Return.Rule.Kind != ReturnRule.KindPayment
            || !owing.Any(q => q.Return.Rule.Id == "gstr-3b" && q.Return.PeriodStart <= e.Return.PeriodStart && q.Return.PeriodEnd >= e.Return.PeriodEnd)).ToList();
        OwedNow = Whole(owing.Sum(e => e.Figures.Amount ?? 0m), currency);
        OwedNowDetail = owing.Count switch
        {
            0 => "Nothing to pay now".Translate(),
            1 => $"{owing[0].Return.Rule.Name}, {ShortPeriod(owing[0].Return)}",
            _ => "{0} returns".TranslateFormat(owing.Count),
        };

        if (toFile.FirstOrDefault() is { } next)
        {
            NextFilingDue = $"{next.Return.Rule.Name} · {DateFormatService.Format(next.Return.Due)}";
            var days = (next.Return.Due - today).Days;
            NextFilingDueDetail = days switch
            {
                < -1 => "Overdue by {0} days".TranslateFormat(-days),
                -1 => "Overdue by 1 day".Translate(),
                0 => "Today".Translate(),
                1 => "Tomorrow".Translate(),
                _ => "In {0} days".TranslateFormat(days),
            };
        }
        else
        {
            NextFilingDue = "—";
            NextFilingDueDetail = "Nothing to file".Translate();
        }

        if (IsComposition)
        {
            FillCompositionCards(data, reg, today, currency);
            return;
        }

        // The latest month or quarter that has ended gives the credit and the GSTR-2B to check.
        var year = IndiaFinancialYear.StartOf(today);
        var ended = GstReturnList.For(data, reg, year, today, _rules, books)
            .Concat(GstReturnList.For(data, reg, year.AddYears(-1), today, _rules, books))
            .Where(e => !e.IsAnnual)
            .ToList();
        var summary = ended.Where(e => e.Return.Rule.Id == "gstr-3b").MaxBy(e => e.Return.PeriodStart);
        var statement = ended.Where(e => e.IsStatement).MaxBy(e => e.Return.PeriodStart);
        ThirdCardValue = Whole(summary?.Figures.Credit ?? 0m, currency);
        ThirdCardDetail = summary == null
            ? "No returns yet".Translate()
            : statement?.Figures.Matched == true && statement.Return.PeriodStart == summary.Return.PeriodStart
                ? "{0}, matched".TranslateFormat(ShortPeriod(summary.Return))
                : "{0}, from your purchases".TranslateFormat(ShortPeriod(summary.Return));
        HasPurchasesToCheck = statement?.Figures.ToCheck != null;
        FourthCardValue = (statement?.Figures.ToCheck ?? 0).ToString(CultureInfo.CurrentCulture);
        FourthCardDetail = statement == null ? "" : "{0}'s GSTR-2B".TranslateFormat(ShortPeriod(statement.Return));
    }

    private void FillCompositionCards(CompanyData data, TaxRegistration reg, DateTime today, string currency)
    {
        var yearStart = IndiaFinancialYear.StartOf(today);
        ThirdCardValue = Whole(GstReturnBooks.Turnover(data, reg, yearStart, today, _rules), currency);
        var method = _rules.For(reg.Country)?.FilingMethods.FirstOrDefault(m => m.Id == reg.FilingMethodId);
        var limit = method?.TurnoverLimitFor(reg.SchemeOption, SalesTaxPeriods.HomeRegionOf(data, reg));
        ThirdCardDetail = limit is { } most ? "Composition limit {0}".TranslateFormat(Whole(most, currency)) : "";
        var rate = method?.Rates.Where(r => r.Option == reg.SchemeOption && r.From <= today).MaxBy(r => r.From)?.Percent;
        FourthCardValue = rate is { } percent ? Percent(percent) : "—";
        FourthCardDetail = rate is { } whole ? "{0} CGST, {0} SGST".TranslateFormat(Percent(whole / 2m)) : "";
        HasPurchasesToCheck = false;
    }

    #region Commands

    [RelayCommand]
    private void OpenDueDates() => App.DueDatesModalViewModel?.Open(DueDateKind.Gst);

    [RelayCommand]
    private void ImportGstr2b()
    {
        if (Openers.TryGetValue("import", out var open))
            open(null);
    }

    [RelayCommand]
    private void SeeReturn(GstReturnRowItem? row)
    {
        if (row != null && Openers.TryGetValue("see:" + row.Entry.Return.Rule.Id, out var open))
            open(row.Entry);
    }

    [RelayCommand]
    private void SeeChanges(GstReturnRowItem? row)
    {
        if (row != null && Openers.TryGetValue("changes:" + row.Entry.Return.Rule.Id, out var open))
            open(row.Entry);
    }

    [RelayCommand]
    private void MatchPurchases(GstReturnRowItem? row)
    {
        if (row != null && Openers.TryGetValue("match", out var open))
            open(row.Entry);
    }

    [RelayCommand]
    private void FileBySms(GstReturnRowItem? row)
    {
        if (row != null)
            App.NilReturnSmsModalViewModel?.Open(row.Entry);
    }

    [RelayCommand]
    private void MarkFiled(GstReturnRowItem? row)
    {
        if (row != null)
            App.GstFileModalViewModel?.Open(row.Entry);
    }

    [RelayCommand]
    private void UndoFiling(GstReturnRowItem? row)
    {
        if (row != null)
            GstFileModalViewModel.UndoFiling(row.Entry);
    }

    #endregion

    #region Text

    /// <summary>What a return is, in English: Sales, Purchases, Summary and payment and so on.</summary>
    public static string WhatOf(ReturnRule rule) => rule.Id switch
    {
        "gstr-1" => "Sales",
        "iff" => "Sales to businesses",
        "gstr-3b" => "Summary and payment",
        "pmt-06" => "Monthly payment",
        "cmp-08" => "Quarterly payment",
        "gstr-4" or "gstr-9" => "Annual return",
        "gstr-9c" => "Reconciliation statement",
        _ when rule.Kind == ReturnRule.KindStatement => "Purchases",
        _ => ""
    };

    /// <summary>The period a return covers, as the Period column shows it: Dec 2026, Oct–Dec 2026 or 2026-27.</summary>
    public static string PeriodText(ScheduledReturn ret)
    {
        var culture = CultureInfo.CurrentCulture;
        return ret.Rule.Due.Frequency switch
        {
            SalesTaxFrequency.Yearly => IndiaFinancialYear.NameOf(ret.PeriodStart),
            SalesTaxFrequency.Quarterly => $"{ret.PeriodStart.ToString("MMM", culture)}–{ret.PeriodEnd.ToString("MMM yyyy", culture)}",
            _ => ret.PeriodStart.ToString("MMM yyyy", culture)
        };
    }

    /// <summary>The period without its year, for a card: December, Oct–Dec or 2026-27.</summary>
    private static string ShortPeriod(ScheduledReturn ret)
    {
        var culture = CultureInfo.CurrentCulture;
        return ret.Rule.Due.Frequency switch
        {
            SalesTaxFrequency.Yearly => IndiaFinancialYear.NameOf(ret.PeriodStart),
            SalesTaxFrequency.Quarterly => $"{ret.PeriodStart.ToString("MMM", culture)}–{ret.PeriodEnd.ToString("MMM", culture)}",
            _ => ret.PeriodStart.ToString("MMMM", culture)
        };
    }

    /// <summary>A heading band's title: December 2026, October–December 2026 or Annual.</summary>
    public static string GroupTitle(GstReturnGroup group)
    {
        var culture = CultureInfo.CurrentCulture;
        return group.Frequency switch
        {
            SalesTaxFrequency.Yearly => "Annual".Translate(),
            SalesTaxFrequency.Quarterly => $"{group.Start.ToString("MMMM", culture)}–{group.End.ToString("MMMM yyyy", culture)}",
            _ => group.Start.ToString("MMMM yyyy", culture)
        };
    }

    public static string StatusText(GstReturnEntry entry) => entry.Status switch
    {
        GstReturnStatus.Filed => entry.Return.Rule.Kind == ReturnRule.KindPayment ? "Paid".Translate() : "Filed".Translate(),
        GstReturnStatus.Ready => "Ready".Translate(),
        GstReturnStatus.NeedsFixing => "Needs fixing".Translate(),
        GstReturnStatus.Checking => "Checking".Translate(),
        GstReturnStatus.Matched => "Matched".Translate(),
        GstReturnStatus.Due => "Due".Translate(),
        GstReturnStatus.Overdue => "Overdue".Translate(),
        GstReturnStatus.Nil => entry.Return.Rule.Kind == ReturnRule.KindPayment ? "Nothing to pay".Translate() : "Nil".Translate(),
        GstReturnStatus.NotFiled => "Not filed".Translate(),
        _ => "Open".Translate()
    };

    public static IndiaTone ToneOf(GstReturnStatus status) => status switch
    {
        GstReturnStatus.Filed or GstReturnStatus.Matched => IndiaTone.Good,
        GstReturnStatus.Overdue => IndiaTone.Danger,
        GstReturnStatus.Due or GstReturnStatus.NeedsFixing => IndiaTone.Warning,
        GstReturnStatus.Ready or GstReturnStatus.Checking or GstReturnStatus.Nil => IndiaTone.Info,
        _ => IndiaTone.Neutral
    };

    /// <summary>An amount in whole rupees, or the company's currency, as the page and its cards show it: ₹1,27,742.</summary>
    public static string Whole(decimal amount, string currency) =>
        MoneyFormat.Format(Math.Round(amount, 0, MidpointRounding.AwayFromZero), currency, CurrencyInfo.GetByCode(currency).Symbol, 0);

    private static string Percent(decimal percent) => percent.ToString("0.##", CultureInfo.CurrentCulture) + "%";

    #endregion
}
