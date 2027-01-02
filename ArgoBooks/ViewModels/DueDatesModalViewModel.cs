using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One row of the Due dates window, in the words and colour it is shown with.</summary>
public sealed class DueDateRowItem
{
    public DueDateRowItem(DueDateRow row, string currency, Action<DueDateRow> open)
    {
        Row = row;
        DateText = DueDatesModalViewModel.DayText(row.Date);
        ExtendedFromText = row.ExtendedFrom is { } from ? DueDatesModalViewModel.DayText(from) : "";
        What = DueDatesModalViewModel.Show(row.What);
        For = DueDatesModalViewModel.Show(row.For);
        AmountText = row.Amount is { } amount ? MoneyFormat.Number(amount, currency) : "";
        Status = DueDatesModalViewModel.StatusText(row);
        Tone = DueDatesModalViewModel.ToneOf(row.Status);
        OpenCommand = new RelayCommand(() => open(row));
    }

    public DueDateRow Row { get; }

    public string DateText { get; }

    /// <summary>The date the rules gave before a government extension moved it, shown struck through; empty when nothing moved it.</summary>
    public string ExtendedFromText { get; }

    public bool IsExtended => ExtendedFromText.Length > 0;

    public string What { get; }

    public string For { get; }

    public string AmountText { get; }

    public string Status { get; }

    public IndiaTone Tone { get; }

    public IRelayCommand OpenCommand { get; }
}

/// <summary>
/// The Due dates window: every return to file and payment to make from today on, gathered by <see cref="DueDatesService"/>
/// from GST, payroll, TDS and income tax. Clicking a row opens the screen where it is prepared or paid.
/// </summary>
public partial class DueDatesModalViewModel : ViewModelBase
{
    private static readonly Dictionary<string, Action<DueDateRow>> Openers = [];

    private readonly DueDatesService _service;
    private readonly Func<DateTime> _today;
    private List<DueDateKind> _kindsOffered = [];
    private bool _loading;

    public DueDatesModalViewModel() : this(DueDatesService.Shared, () => DateTime.Today)
    {
    }

    /// <param name="today">The day the list is drawn for, which tests set.</param>
    public DueDatesModalViewModel(DueDatesService service, Func<DateTime> today)
    {
        _service = service;
        _today = today;
        _spans = SpansFor(today(), null);
        _kinds = KindLabels([]);
    }

    public ObservableCollection<DueDateRowItem> DueDates { get; } = [];

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private IReadOnlyList<string> _spans;

    [ObservableProperty]
    private int _spanIndex = 1;

    /// <summary>All, then one filter for each kind of date the company's country has.</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _kinds;

    [ObservableProperty]
    private int _kindIndex;

    [ObservableProperty]
    private bool _remindBeforeDueDates = true;

    [ObservableProperty]
    private bool _hasDueDates;

    /// <summary>Opens the window, showing only one kind of date when <paramref name="kind"/> is given.</summary>
    public void Open(DueDateKind? kind = null)
    {
        _loading = true;
        var data = App.CompanyManager?.CompanyData;
        RemindBeforeDueDates = data?.Settings.Notifications.DueDateReminders ?? true;
        var span = SpanIndex >= 0 ? SpanIndex : 1;
        var spans = SpansFor(_today(), data?.Settings.Company.Country);
        if (!spans.SequenceEqual(Spans))
            Spans = spans;
        SpanIndex = span;
        _kindsOffered = data == null ? [] : [.. _service.KindsFor(data)];
        var kinds = KindLabels(_kindsOffered);
        if (!kinds.SequenceEqual(Kinds))
            Kinds = kinds;
        KindIndex = kind is { } only ? _kindsOffered.IndexOf(only) + 1 : 0;
        _loading = false;

        Refresh();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    /// <summary>Reads the list again from every provider, for the span and kind chosen.</summary>
    public void Refresh()
    {
        DueDates.Clear();
        var data = App.CompanyManager?.CompanyData;
        if (data != null)
        {
            var today = _today().Date;
            var currency = data.Settings.Localization.Currency;
            DueDateKind? kind = KindIndex > 0 && KindIndex <= _kindsOffered.Count ? _kindsOffered[KindIndex - 1] : null;
            foreach (var row in _service.Between(data, today, Until(today, SpanIndex, data.Settings.Company.Country), kind))
                DueDates.Add(new DueDateRowItem(row, currency, OpenRow));
        }
        HasDueDates = DueDates.Count > 0;
    }

    partial void OnSpanIndexChanged(int value)
    {
        if (!_loading && value >= 0)
            Refresh();
    }

    partial void OnKindIndexChanged(int value)
    {
        if (!_loading && value >= 0)
            Refresh();
    }

    partial void OnRemindBeforeDueDatesChanged(bool value)
    {
        var manager = App.CompanyManager;
        if (_loading || manager?.CompanyData?.Settings.Notifications is not { } settings || settings.DueDateReminders == value)
            return;

        settings.DueDateReminders = value;
        manager.MarkChangedWithoutUndo();
    }

    /// <summary>
    /// Sets what clicking a row whose item names <paramref name="name"/> in its Opens does. A part of the books registers this when it
    /// wires the screen that prepares or pays its dates; a kind's name (gst, payroll, tds, income-tax) replaces that kind's page.
    /// </summary>
    public static void RegisterOpener(string name, Action<DueDateRow> open) => Openers[name] = open;

    private void OpenRow(DueDateRow row)
    {
        IsOpen = false;
        if ((row.Opens is { } name && Openers.TryGetValue(name, out var open)) || Openers.TryGetValue(KindName(row.Kind), out open))
            open(row);
        else
            OpenKindPage(row.Kind);
    }

    private static string KindName(DueDateKind kind) => kind switch
    {
        DueDateKind.Gst => "gst",
        DueDateKind.Payroll => "payroll",
        DueDateKind.Tds => "tds",
        _ => "income-tax",
    };

    private static void OpenKindPage(DueDateKind kind)
    {
        switch (kind)
        {
            case DueDateKind.Gst:
                App.NavigationService?.NavigateTo(PageNames.SalesTax);
                break;
            case DueDateKind.Payroll:
                App.NavigationService?.NavigateTo("PayRuns");
                break;
            case DueDateKind.Tds:
                App.NavigationService?.NavigateTo(PageNames.Suppliers);
                break;
            default:
                App.TaxSummaryModalViewModel?.Open();
                break;
        }
    }

    /// <summary>The last day a span shows: 30, 60 or 90 days on, or the end of the tax year of the company's <paramref name="country"/>.</summary>
    public static DateTime Until(DateTime today, int spanIndex, string? country = null) => spanIndex switch
    {
        0 => today.AddDays(30),
        2 => today.AddDays(90),
        3 => TaxYearEnd(today, country),
        _ => today.AddDays(60),
    };

    /// <summary>The last day of the tax year holding the date: the end of February in South Africa, 31 December in Singapore, Ireland, Czechia and the Philippines, and 31 March, India's, for any other company.</summary>
    public static DateTime TaxYearEnd(DateTime today, string? country) =>
        CraFormat.IsSouthAfrica(country) ? new DateTime(today.Month >= 3 ? today.Year + 1 : today.Year, 3, 1).AddDays(-1)
        : IsCalendarYear(country) ? new DateTime(today.Year, 12, 31)
        : IndiaFinancialYear.EndOf(today);

    private static bool IsCalendarYear(string? country) =>
        CraFormat.IsSingapore(country) || CraFormat.IsIreland(country) || CzechIds.IsCzechia(country)
        || (Core.Services.SgPhRelease.Ready && Core.Services.Philippines.BirPack.IsPhilippines(country));

    private static IReadOnlyList<string> SpansFor(DateTime today, string? country) =>
        ["Next 30 days".Translate(), "Next 60 days".Translate(), "Next 90 days".Translate(), RestOfTaxYear(today, country)];

    // SARS names a tax year by the year it ends in, so 1 March 2026 to 28 February 2027 is the 2027 tax year.
    private static string RestOfTaxYear(DateTime today, string? country) =>
        CraFormat.IsSouthAfrica(country) ? "Rest of the {0} tax year".TranslateFormat(TaxYearEnd(today, country).Year.ToString(CultureInfo.InvariantCulture))
        : IsCalendarYear(country) ? "Rest of {0}".TranslateFormat(today.Year.ToString(CultureInfo.InvariantCulture))
        : "Rest of {0}".TranslateFormat(IndiaFinancialYear.NameOf(today));

    private static IReadOnlyList<string> KindLabels(IEnumerable<DueDateKind> kinds) => ["All".Translate(), .. kinds.Select(KindLabel)];

    private static string KindLabel(DueDateKind kind) => kind switch
    {
        DueDateKind.Gst => "GST".Translate(),
        DueDateKind.Payroll => "Payroll".Translate(),
        DueDateKind.Tds => "TDS".Translate(),
        DueDateKind.IncomeTax => "Income tax".Translate(),
        _ => kind.ToString(),
    };

    /// <summary>A day as the list shows it: Fri 15 Jan.</summary>
    public static string DayText(DateTime date) => date.ToString("ddd d MMM", CultureInfo.InvariantCulture);

    /// <summary>The text of a due date in the current language, with any dates in it written as 15 Jan.</summary>
    public static string Show(DueText text)
    {
        var translated = text.English.Translate();
        return text.Args.Length == 0 ? translated : string.Format(translated, text.Args.Select(ShowArg).ToArray());
    }

    private static object ShowArg(object arg) => arg switch
    {
        DueText text => Show(text),
        DateTime date => date.ToString("d MMM", CultureInfo.InvariantCulture),
        _ => arg,
    };

    public static string StatusText(DueDateRow row) => row.Status switch
    {
        DueDateStatus.Done => (row.Task == DueDateTask.Pay ? "Paid {0}" : "Filed {0}").TranslateFormat(row.DoneOn!.Value.ToString("d MMM", CultureInfo.InvariantCulture)),
        DueDateStatus.Overdue => "Overdue".Translate(),
        DueDateStatus.DueToday => "Due today".Translate(),
        DueDateStatus.Due => "Due".Translate(),
        DueDateStatus.Ready => "Ready".Translate(),
        _ => "Open".Translate(),
    };

    public static IndiaTone ToneOf(DueDateStatus status) => status switch
    {
        DueDateStatus.Done => IndiaTone.Good,
        DueDateStatus.Overdue => IndiaTone.Danger,
        DueDateStatus.DueToday or DueDateStatus.Due => IndiaTone.Warning,
        DueDateStatus.Ready => IndiaTone.Info,
        _ => IndiaTone.Neutral,
    };
}
