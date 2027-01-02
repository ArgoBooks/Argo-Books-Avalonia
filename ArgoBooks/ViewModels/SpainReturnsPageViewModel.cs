using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A heading band on the AEAT Returns page: a quarter or the year's annual returns.</summary>
public sealed record SpainReturnGroupItem(string Title);

/// <summary>One return on the AEAT Returns page, in the words it is shown with and the actions it offers.</summary>
public sealed class SpainReturnRowItem
{
    public SpainReturnRowItem(SpainPeriod period, SpainReturnForm form, SpainFiledReturn? filed, DateTime today, string currency)
    {
        Period = period;
        Return = "Modelo {0}".TranslateFormat(period.Code);
        What = SpainReturnsPageViewModel.WhatOf(period.Model);
        PeriodText = period.PeriodText;
        Due = DateFormatService.Format(period.Due);
        var ended = period.End < today;
        (Status, Tone) = filed != null ? ("Filed".Translate(), IndiaTone.Good)
            : !ended ? ("Open".Translate(), IndiaTone.Neutral)
            : today > period.Due ? ("Overdue".Translate(), IndiaTone.Danger)
            : (period.Due - today).Days <= 31 ? ("Due".Translate(), IndiaTone.Warning)
            : ("Ready".Translate(), IndiaTone.Info);
        Amount = SpainReturnsPageViewModel.AmountText(form, filed, currency);
        Filed = filed != null ? DateFormatService.Format(filed.FiledOn) : "";
        Note = filed?.Receipt != null ? "Justificante {0}".TranslateFormat(filed.Receipt)
            : filed == null && ended && period.DebitBy is { } debit && today <= debit ? "Direct debit until {0}".TranslateFormat(DateFormatService.Format(debit))
            : "";
        CanMarkFiled = filed == null && ended;
        CanUndoFiling = filed != null;
    }

    public SpainPeriod Period { get; }

    public string Return { get; }

    public string What { get; }

    public string PeriodText { get; }

    public string Due { get; }

    public string Status { get; }

    public IndiaTone Tone { get; }

    public string Amount { get; }

    public string Filed { get; }

    public string Note { get; }

    public bool HasNote => Note.Length > 0;

    public bool CanMarkFiled { get; }

    public bool CanUndoFiling { get; }
}

/// <summary>The AEAT Returns page, in the Sales Tax page's place for a Spanish company: each model by quarter with its status, its window and Mark as filed.</summary>
public partial class SpainReturnsPageViewModel : SortablePageViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly Func<DateTime> _today;
    private IReadOnlyList<int> _years = [];
    private bool _loading;

    /// <summary>The page's name in the sidebar, which the sidebar translates when it shows it.</summary>
    public const string SidebarLabel = "AEAT Returns";

    public SpainReturnsPageViewModel() : this(() => App.CompanyManager?.CompanyData, () => DateTime.Today)
    {
        // Statuses move on with the date and with changes made on other pages, so it reloads each time it is opened.
        EnableDeferredUndoRefresh(p => p == PageNames.SalesTax, Reload, onNavigatedHere: Reload);
        CurrencyService.CurrencyChanged += OnChanged;
        DateFormatService.DateFormatChanged += OnChanged;
    }

    public SpainReturnsPageViewModel(Func<CompanyData?> data, Func<DateTime> today)
    {
        _data = data;
        _today = today;
        FilingsChanged += OnChanged;
        Reload();
    }

    /// <summary>Raised when a return is marked filed from its window, so the page reads its list again.</summary>
    public static event EventHandler? FilingsChanged;

    public static void RaiseFilingsChanged() => FilingsChanged?.Invoke(null, EventArgs.Empty);

    public override void Cleanup()
    {
        base.Cleanup();
        FilingsChanged -= OnChanged;
        CurrencyService.CurrencyChanged -= OnChanged;
        DateFormatService.DateFormatChanged -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => Reload();

    protected override void OnSortOrPageChanged() => Reload();

    /// <summary>True for a company whose Sales Tax page is the AEAT Returns page: a Spanish one.</summary>
    public static bool AppliesTo(CompanyData? data) => SpainRelease.IsOn(data);

    public ObservableCollection<object> Rows { get; } = [];

    [ObservableProperty]
    private IReadOnlyList<string> _yearNames = [];

    [ObservableProperty]
    private int _yearIndex;

    partial void OnYearIndexChanged(int value)
    {
        if (!_loading && value >= 0)
            Reload();
    }

    [ObservableProperty]
    private string _owedNow = "";

    [ObservableProperty]
    private string _owedNowDetail = "";

    [ObservableProperty]
    private string _nextFilingDue = "";

    [ObservableProperty]
    private string _nextFilingDueDetail = "";

    [ObservableProperty]
    private string _ivaCardLabel = "";

    [ObservableProperty]
    private string _ivaCardValue = "";

    [ObservableProperty]
    private string _ivaCardDetail = "";

    [ObservableProperty]
    private string _irpfCardLabel = "";

    [ObservableProperty]
    private string _irpfCardValue = "";

    [ObservableProperty]
    private string _irpfCardDetail = "";

    /// <summary>Reads the returns again for the chosen year.</summary>
    public void Reload()
    {
        Rows.Clear();
        var data = _data();
        var today = _today().Date;
        if (data == null)
            return;

        // The year whose last quarter has ended most recently comes first, so January still opens on the year being closed.
        var latest = today.AddMonths(-3).Year;
        var first = Math.Min(latest, data.Invoices.Select(i => i.IssueDate.Year).DefaultIfEmpty(latest).Min());
        var years = Enumerable.Range(first, latest - first + 2).Reverse().ToList();
        _loading = true;
        var chosen = YearIndex >= 0 && YearIndex < _years.Count ? _years[YearIndex] : latest;
        _years = years;
        var names = years.Select(y => y.ToString(CultureInfo.InvariantCulture)).ToList();
        if (!names.SequenceEqual(YearNames))
            YearNames = names;
        YearIndex = Math.Max(0, years.IndexOf(chosen));
        _loading = false;

        var currency = data.Settings.Localization.Currency;
        var t = LanguageServiceTranslationProvider.Instance;
        var year = years[YearIndex];
        var periods = SpainReturns.For(data, year);
        var forms = periods.ToDictionary(p => p, p => SpainReturns.Build(data, p, t));
        foreach (var group in periods.GroupBy(p => p.Quarter).OrderBy(g => g.Key == 0 ? 5 : g.Key))
        {
            Rows.Add(new SpainReturnGroupItem(GroupTitle(year, group.Key)));
            foreach (var period in group)
                Rows.Add(new SpainReturnRowItem(period, forms[period], SpainReturns.Filed(data, period), today, currency));
        }

        FillCards(data, today, currency, t);
    }

    private void FillCards(CompanyData data, DateTime today, string currency, ITranslationProvider t)
    {
        var toFile = new[] { today.Year - 1, today.Year }
            .SelectMany(y => SpainReturns.For(data, y))
            .Where(p => p.End < today && SpainReturns.Filed(data, p) == null)
            .OrderBy(p => p.Due).ThenBy(p => p.Model)
            .ToList();
        var owing = toFile.Select(p => (Period: p, Form: SpainReturns.Build(data, p, t)))
            .Where(x => x.Form.ResultKind == SpainResultKind.ToPay).ToList();
        OwedNow = Money(owing.Sum(x => x.Form.Result), currency);
        OwedNowDetail = owing.Count switch
        {
            0 => "Nothing to pay now".Translate(),
            1 => "Modelo {0}, {1}".TranslateFormat(owing[0].Period.Code, owing[0].Period.PeriodText),
            _ => string.Join(" · ", owing.Select(x => x.Period.Code))
        };

        if (toFile.FirstOrDefault() is { } next)
        {
            NextFilingDue = "Modelo {0} · {1}".TranslateFormat(next.Code, DateFormatService.Format(next.Due));
            var days = (next.Due - today).Days;
            NextFilingDueDetail = days switch
            {
                < -1 => "Overdue by {0} days".TranslateFormat(-days),
                -1 => "Overdue by 1 day".Translate(),
                0 => "Today".Translate(),
                1 => "Tomorrow".Translate(),
                _ => "In {0} days".TranslateFormat(days)
            };
        }
        else
        {
            NextFilingDue = "—";
            NextFilingDueDetail = "Nothing to file".Translate();
        }

        // The quarter in progress, or the one just ended while its 303 is still to file.
        var quarter = toFile.FirstOrDefault(p => p.Model == SpainModel.M303)
                      ?? new SpainPeriod(SpainModel.M303, today.Year, (today.Month - 1) / 3 + 1);
        var iva = SpainReturns.Build(data, quarter, t);
        IvaCardLabel = "IVA, {0}".TranslateFormat(quarter.PeriodText);
        IvaCardValue = Money(Math.Abs(iva.Result), currency);
        IvaCardDetail = iva.ResultKind switch
        {
            SpainResultKind.ToPay => "To pay with Modelo 303".Translate(),
            SpainResultKind.ToCarryForward => "To carry forward".Translate(),
            SpainResultKind.ToRefund => "To have refunded".Translate(),
            _ => "Nothing to pay".Translate()
        };

        var year = quarter.Year;
        if (SpainCompany.IsAutonomo(data))
        {
            IrpfCardLabel = "IRPF withheld by customers".Translate();
            IrpfCardValue = Money(data.Invoices.Where(i => i.IssueDate.Year == year && i.Status is not (Core.Enums.InvoiceStatus.Draft or Core.Enums.InvoiceStatus.Cancelled))
                .Sum(i => i.Spain?.IrpfAmount ?? 0m), currency);
            IrpfCardDetail = "{0}, already paid towards your IRPF".TranslateFormat(year);
        }
        else
        {
            IrpfCardLabel = "IRPF you withheld".Translate();
            var withheld = data.Expenses.Where(e => e.Date.Year == year && e.Spain != null).Sum(e => e.Spain!.Amount);
            IrpfCardValue = Money(withheld, currency);
            IrpfCardDetail = "{0}, paid with Modelos 111 and 115".TranslateFormat(year);
        }
    }

    private static string GroupTitle(int year, int quarter)
    {
        var culture = CultureInfo.CurrentCulture;
        if (quarter == 0)
            return "Annual returns, {0}".TranslateFormat(year);
        var start = new DateTime(year, (quarter - 1) * 3 + 1, 1);
        return $"{start.ToString("MMMM", culture)}–{start.AddMonths(2).ToString("MMMM yyyy", culture)}";
    }

    public static string WhatOf(SpainModel model) => model switch
    {
        SpainModel.M303 => "IVA for the quarter".Translate(),
        SpainModel.M130 => "IRPF payment on account".Translate(),
        SpainModel.M111 => "IRPF withheld from professionals".Translate(),
        SpainModel.M115 => "IRPF withheld from rent".Translate(),
        SpainModel.M390 => "IVA summary for the year".Translate(),
        SpainModel.M190 => "Year's summary of Modelo 111".Translate(),
        SpainModel.M180 => "Year's summary of Modelo 115".Translate(),
        _ => "Customers and suppliers over 3,005.06 €".Translate()
    };

    public static string AmountText(SpainReturnForm form, SpainFiledReturn? filed, string currency)
    {
        if (form.ResultKind == SpainResultKind.Informative)
            return form.Period.Model switch
            {
                SpainModel.M347 => form.Result == 0 ? "Nothing to declare".Translate()
                    : form.Result == 1 ? "1 customer or supplier".Translate() : "{0} customers and suppliers".TranslateFormat(form.Result),
                SpainModel.M390 => "{0} for the year".TranslateFormat(Money(form.Result, currency)),
                _ => "{0} withheld".TranslateFormat(Money(form.Result, currency))
            };
        var amount = filed?.Result ?? form.Result;
        return form.ResultKind switch
        {
            SpainResultKind.ToPay => (filed != null ? "{0} paid" : "{0} to pay").TranslateFormat(Money(amount, currency)),
            SpainResultKind.ToCarryForward => "{0} to carry forward".TranslateFormat(Money(-amount, currency)),
            SpainResultKind.ToRefund => "{0} to refund".TranslateFormat(Money(-amount, currency)),
            _ => "Nothing to pay".Translate()
        };
    }

    public static string Money(decimal amount, string currency) =>
        MoneyFormat.Format(amount, currency, CurrencyInfo.GetByCode(currency).Symbol, 2);

    [RelayCommand]
    private void SeeReturn(SpainReturnRowItem? row)
    {
        if (row != null)
            App.SpainReturnModalViewModel?.Open(row.Period);
    }

    [RelayCommand]
    private void MarkFiled(SpainReturnRowItem? row)
    {
        if (row == null || _data() is not { } data)
            return;
        var form = SpainReturns.Build(data, row.Period, LanguageServiceTranslationProvider.Instance);
        RecordFiling(data, row.Period, new SpainFiledReturn
        {
            Model = row.Period.Code, Year = row.Period.Year, Quarter = row.Period.Quarter, FiledOn = _today().Date, Result = form.Result
        });
    }

    [RelayCommand]
    private void UndoFiling(SpainReturnRowItem? row)
    {
        if (row == null || _data() is not { SpainFiledReturns: { } filed } data || SpainReturns.Filed(data, row.Period) is not { } entry)
            return;
        var index = filed.IndexOf(entry);
        void Take()
        {
            data.SpainFiledReturns?.Remove(entry);
            Changed();
        }
        void Put()
        {
            var list = data.SpainFiledReturns ??= [];
            list.Insert(Math.Min(index, list.Count), entry);
            Changed();
        }
        Take();
        App.UndoRedoManager.RecordAction(new DelegateAction("Undo filing of Modelo {0} {1}".TranslateFormat(row.Period.Code, row.Period.PeriodText), Put, Take));
    }

    /// <summary>Marks a return filed and records the undo that takes the mark off again.</summary>
    public static void RecordFiling(CompanyData data, SpainPeriod period, SpainFiledReturn filed)
    {
        void Add()
        {
            (data.SpainFiledReturns ??= []).Add(filed);
            Changed();
        }
        void Take()
        {
            data.SpainFiledReturns?.Remove(filed);
            Changed();
        }
        Add();
        App.UndoRedoManager.RecordAction(new DelegateAction("Mark Modelo {0} {1} as filed".TranslateFormat(period.Code, period.PeriodText), Take, Add));
    }

    private static void Changed()
    {
        App.CompanyManager?.MarkAsChanged();
        RaiseFilingsChanged();
    }
}
