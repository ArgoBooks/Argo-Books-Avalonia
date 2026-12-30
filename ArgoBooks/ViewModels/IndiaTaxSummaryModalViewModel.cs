using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.TaxReturn;
using ArgoBooks.Core.Services.TaxReturn.India;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>India's Tax Return Summary: the owner's ITR-4 or ITR-3 figures, the tax they come to, and the advance tax paid during the year.</summary>
public partial class IndiaTaxSummaryModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _company;
    private readonly Func<DateTime> _today;
    private readonly bool _ownBooks;
    private IndiaTaxReturn? _summary;
    private readonly List<TaxLineOption> _lineOptions = [];
    private string? _stateOnOpen;
    private HistoryFields.TaxSummaryState? _historyOnOpen;
    private bool _refillingYears;
    private bool _showingInputs;

    public IndiaTaxSummaryModalViewModel() : this(null, null)
    {
    }

    /// <param name="company">The books to show, which tests give; null shows the open company's and fetches the exchange rates they need.</param>
    /// <param name="today">The day the figures are for, which tests set; null is today.</param>
    public IndiaTaxSummaryModalViewModel(Func<CompanyData?>? company, Func<DateTime>? today)
    {
        _ownBooks = company != null;
        _company = company ?? (() => App.CompanyManager?.CompanyData);
        _today = today ?? (() => DateTime.Today);
        Regimes = ["New regime".Translate(), "Old regime".Translate()];
    }

    private DateTime Today => _today().Date;

    #region Window

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>Set when the business files a return the summary doesn't cover, in place of the figures.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasForm), nameof(ShowsFigures), nameof(ShowsMissingRules))]
    private string? _otherReturnText;

    public bool HasForm => OtherReturnText == null;

    /// <summary>Which return the figures are for, and why.</summary>
    [ObservableProperty]
    private string _formText = string.Empty;

    /// <summary>Which year's printed form the line numbers follow, while the year's own forms aren't out.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFormYearText))]
    private string? _formYearText;

    public bool HasFormYearText => !string.IsNullOrEmpty(FormYearText);

    public ObservableCollection<TaxYearChoice> AvailableYears { get; } = [];

    public TaxYearChoice? SelectedYearChoice
    {
        get => AvailableYears.FirstOrDefault(y => y.Year == SelectedYear);
        set => SelectedYear = value?.Year;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedYearChoice))]
    private int? _selectedYear;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummaryTab), nameof(IsCategoriesTab), nameof(IsAdvanceTab))]
    private int _selectedTabIndex;

    public bool IsSummaryTab => SelectedTabIndex == 0;

    public bool IsCategoriesTab => SelectedTabIndex == 1;

    public bool IsAdvanceTab => SelectedTabIndex == 2;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WaitingText))]
    private bool _ratesFailed;

    public bool IsWaitingForRates => HasForm && _summary is { NeedsRates: true };

    public bool ShowsFigures => HasForm && _summary is { NeedsRates: false, Rules: not null };

    /// <summary>True for a year the rules file doesn't cover yet, which shows why in place of the figures.</summary>
    public bool ShowsMissingRules => HasForm && _summary is { NeedsRates: false, Rules: null };

    public string MissingRulesText => string.Join(" ", Problems);

    public string WaitingText => RatesFailed
        ? "Could not get the exchange rates for {0}. Check your internet connection, then open this window again.".TranslateFormat(YearShown)
        : "Getting exchange rates for {0}...".TranslateFormat(YearShown);

    private string YearShown => _summary?.YearName ?? IndiaFinancialYear.NameOf(Today);

    public string FooterText => _summary is not { } summary ? string.Empty
        : "Enter these in the income tax e-filing portal's {0} with your return.".TranslateFormat(FormName(summary.Form))
          + (summary.ReturnDue is { } due && due >= Today ? " " + "Due {0}.".TranslateFormat(LongDate(due)) : string.Empty);

    public bool CanDownload => ShowsFigures && _summary is { CanDownload: true };

    private static string FormName(TaxForm form) => form == TaxForm.Itr3 ? "ITR-3" : "ITR-4";

    #endregion

    #region Choices

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsOptOutNote))]
    private bool _usesPresumptiveScheme = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsOptOutNote))]
    private bool _canChoosePresumptive = true;

    /// <summary>Leaving the scheme bars it for five years, which the note under the box says once it is off.</summary>
    public bool ShowsOptOutNote => CanChoosePresumptive && !UsesPresumptiveScheme;

    public IReadOnlyList<string> Regimes { get; }

    [ObservableProperty]
    private int _regimeIndex;

    partial void OnUsesPresumptiveSchemeChanged(bool value)
    {
        if (!_showingInputs)
            Dispatcher.UIThread.Post(() => ChangeInputs(inputs => inputs.IndiaPresumptive = value));
    }

    partial void OnRegimeIndexChanged(int value)
    {
        if (!_showingInputs && value >= 0)
            Dispatcher.UIThread.Post(() => ChangeInputs(inputs => inputs.IndiaOldRegime = value == 1));
    }

    #endregion

    #region Summary

    public ObservableCollection<IndiaTaxSectionViewModel> Sections { get; } = [];

    public ObservableCollection<string> Problems { get; } = [];

    public ObservableCollection<string> Notes { get; } = [];

    public bool HasProblems => Problems.Count > 0;

    public bool HasNotes => Notes.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAuditText))]
    private string? _auditText;

    public bool HasAuditText => !string.IsNullOrEmpty(AuditText);

    #endregion

    #region Categories

    public ObservableCollection<TaxCategoryRowViewModel> Categories { get; } = [];

    public bool HasCategories => Categories.Count > 0;

    public string CategoriesText => "Your expense categories go on these ITR-3 lines when the return is made from your books.".Translate();

    public string NoCategoriesText => "Expense categories with spending in {0} show here.".TranslateFormat(YearShown);

    #endregion

    #region Advance tax

    [ObservableProperty]
    private string _advanceTaxIntro = string.Empty;

    public ObservableCollection<IndiaAdvanceTaxRowViewModel> AdvanceTaxRows { get; } = [];

    public bool HasAdvanceTaxRows => AdvanceTaxRows.Count > 0;

    public ObservableCollection<IndiaAdvanceTaxPaymentViewModel> Payments { get; } = [];

    public bool HasPayments => Payments.Count > 0;

    /// <summary>The TDS and TCS customers took from the sales, as typed.</summary>
    [ObservableProperty]
    private string _taxOthersTook = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _paymentDate;

    [ObservableProperty]
    private string _paymentAmount = string.Empty;

    [ObservableProperty]
    private string _bsrCode = string.Empty;

    [ObservableProperty]
    private string _challanNumber = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPaymentError))]
    private string? _paymentError;

    public bool HasPaymentError => !string.IsNullOrEmpty(PaymentError);

    [ObservableProperty]
    private string _challanText = string.Empty;

    partial void OnTaxOthersTookChanged(string value)
    {
        if (_showingInputs)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            var amount = ParseAmount(value);
            ChangeInputs(inputs => inputs.IndiaTaxCredited = amount is { } typed && typed > 0m ? typed : 0m);
        });
    }

    /// <summary>Keeps an advance tax payment with the challan's BSR code and serial number, which the return uses to find it.</summary>
    [RelayCommand]
    private void RecordPayment()
    {
        PaymentError = null;
        var amount = ParseAmount(PaymentAmount);
        var bsr = BsrCode.Trim();
        var challan = ChallanNumber.Trim();
        if (PaymentDate is not { } date)
            PaymentError = "Choose the day you paid.".Translate();
        else if (amount is not > 0m)
            PaymentError = "Enter the amount you paid.".Translate();
        else if (bsr.Length != 7 || !bsr.All(char.IsDigit))
            PaymentError = "The BSR code is the 7 digits on the challan.".Translate();
        else if (challan.Length is 0 or > 5 || !challan.All(char.IsDigit))
            PaymentError = "The challan no. is up to 5 digits on the challan.".Translate();
        if (PaymentError != null || PaymentDate is not { } paid || amount is not { } paidAmount)
            return;

        ChangeInputs(inputs => inputs.AdvanceTaxPayments.Add(new AdvanceTaxPayment
        {
            Date = paid.Date, Amount = Math.Round(paidAmount, 2, MidpointRounding.AwayFromZero), BsrCode = bsr, ChallanNumber = challan
        }));
        PaymentAmount = string.Empty;
        BsrCode = string.Empty;
        ChallanNumber = string.Empty;
        PaymentDate = null;
    }

    private void RemovePayment(AdvanceTaxPayment payment) =>
        ChangeInputs(inputs => inputs.AdvanceTaxPayments.Remove(payment));

    #endregion

    #region Opening and closing

    /// <summary>Opens the window on the tax year running today, or on a note naming the return a firm, company or trust files.</summary>
    public void Open() => Open(0);

    /// <summary>Opens the window on its advance tax tab, as a due date's row does.</summary>
    public void OpenAdvanceTax() => Open(2);

    private void Open(int tab)
    {
        if (_company() is not { } data || !IndiaIncomeTax.IsIndia(data))
            return;

        IndiaIncomeTaxRulesService.CheckForUpdateOnce();
        StatusMessage = string.Empty;
        RatesFailed = false;
        SelectedTabIndex = tab;
        Sections.Clear();
        Categories.Clear();

        if (TaxSummaryService.FormFor(data) == null)
        {
            _summary = null;
            OtherReturnText = TaxSummaryModalViewModel.OtherReturnNote(TaxSummaryService.OtherReturnFor(data));
            Refresh();
            IsOpen = true;
            return;
        }

        OtherReturnText = null;
        if (_lineOptions.Count == 0)
            _lineOptions.AddRange(OptionsFor());

        var current = IndiaFinancialYear.StartOf(Today).Year + 1;
        var years = TaxSummaryService.Years(data).Where(y => y <= current).Append(current).Distinct().OrderDescending().ToList();
        _refillingYears = true;
        AvailableYears.Clear();
        foreach (var year in years)
            AvailableYears.Add(new TaxYearChoice(year, YearName(year, current)));
        _stateOnOpen = StoredState(data);
        _historyOnOpen = HistoryFields.CaptureTaxSummary(data);
        SelectedYear = null;
        SelectedYear = current;
        _refillingYears = false;

        if (!_ownBooks && App.PendingConversionService is { } conversions)
        {
            conversions.PendingConversionsProcessed -= OnPendingConversionsProcessed;
            conversions.PendingConversionsProcessed += OnPendingConversionsProcessed;
        }

        Rebuild();
        IsOpen = true;
        _ = FetchRatesAsync();
    }

    private static string YearName(int year, int current)
    {
        var name = IndiaFinancialYear.NameOf(new DateTime(year - 1, 4, 1));
        return year == current ? "{0} · so far".TranslateFormat(name) : name;
    }


    [RelayCommand]
    private void Close()
    {
        if (App.PendingConversionService is { } conversions)
            conversions.PendingConversionsProcessed -= OnPendingConversionsProcessed;

        RecordEdit();
        IsOpen = false;
    }

    /// <summary>Shows every income tax due date, closing this window first so the list isn't behind it.</summary>
    [RelayCommand]
    private void OpenDueDates()
    {
        Close();
        App.DueDatesModalViewModel?.Open(DueDateKind.IncomeTax);
    }

    partial void OnSelectedYearChanged(int? value)
    {
        if (value.HasValue && !_refillingYears)
        {
            RatesFailed = false;
            Sections.Clear();
            Categories.Clear();
            Rebuild();
            _ = FetchRatesAsync();
        }
    }

    /// <summary>Fetches every exchange rate the year's figures and Balance Sheet convert at, then shows the figures again.</summary>
    private async Task FetchRatesAsync()
    {
        if (_ownBooks)
            return;
        try
        {
            if (_company() is not { } data || SelectedYear is not { } year)
                return;

            var end = TaxSummaryService.Period(data, year).End;
            var dates = TaxSummaryService.RateDates(data, year)
                .Concat(DisplayCurrency.ReportDates(data, end < DateTime.Today ? end : DateTime.Today))
                .Select(d => d.Date).Where(d => d <= DateTime.Today).Distinct().ToList();
            if (ExchangeRateService.Instance is { } rates && dates.Count > 0)
                await new RateReadinessService(rates, new ConnectivityService(), App.ErrorLogger).EnsureRatesAsync(dates);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!IsOpen || SelectedYear != year)
                    return;
                Rebuild();
                RatesFailed = _summary is { NeedsRates: true };
            });
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogWarning($"Could not fetch exchange rates for the India tax return summary: {ex.Message}", "ExchangeRate");
        }
    }

    private void OnPendingConversionsProcessed(object? sender, PendingConversionsProcessedEventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsOpen)
                return;
            Rebuild();
            if (IsWaitingForRates)
            {
                RatesFailed = false;
                _ = FetchRatesAsync();
            }
        });

    #endregion

    #region Saving and undo

    /// <summary>Changes the shown year's stored inputs, keeping a year that had nothing stored once something in it changes.</summary>
    private void ChangeInputs(Action<TaxSummaryYear> change)
    {
        if (!IsOpen || _company() is not { } data || SelectedYear is not { } year)
            return;

        var inputs = TaxSummaryService.InputsFor(data, year);
        if (!data.TaxSummaryYears.Contains(inputs))
            data.TaxSummaryYears.Add(inputs);
        change(inputs);
        App.CompanyManager?.MarkChangedWithoutUndo();
        Rebuild();
    }

    private static string StoredState(CompanyData data) =>
        JsonSerializer.Serialize(new StoredChoices(data.TaxCategoryLines, data.TaxSummaryYears));

    private sealed record StoredChoices(List<TaxCategoryLine> Lines, List<TaxSummaryYear> Years);

    /// <summary>One undo entry for the whole visit, since every choice and figure saves as soon as it changes.</summary>
    private void RecordEdit()
    {
        if (_stateOnOpen is not { } before || _company() is not { } data)
            return;

        var after = StoredState(data);
        _stateOnOpen = null;
        if (after == before)
            return;

        void Apply(string state)
        {
            var stored = JsonSerializer.Deserialize<StoredChoices>(state)!;
            data.TaxCategoryLines.Clear();
            data.TaxCategoryLines.AddRange(stored.Lines);
            data.TaxSummaryYears.Clear();
            data.TaxSummaryYears.AddRange(stored.Years);
            App.CompanyManager?.MarkAsChanged();
        }

        if (_historyOnOpen is { } history)
            HistoryFields.NoteTaxSummary(history, data, india: true);
        _historyOnOpen = null;
        App.UndoRedoManager.RecordAction(new DelegateAction("Edit tax return summary", () => Apply(before), () => Apply(after)));
    }

    #endregion

    #region Figures

    private void Rebuild()
    {
        StatusMessage = string.Empty;
        if (_company() is not { } data || SelectedYear is not { } year || !HasForm)
        {
            _summary = null;
            Refresh();
            return;
        }

        var summary = IndiaIncomeTax.Build(data, year, Today);
        _summary = summary;
        var inputs = TaxSummaryService.InputsFor(data, year);

        _showingInputs = true;
        UsesPresumptiveScheme = summary.Presumptive;
        CanChoosePresumptive = summary.CanUsePresumptive;
        RegimeIndex = inputs.IndiaOldRegime ? 1 : 0;
        TaxOthersTook = inputs.IndiaTaxCredited == 0m ? string.Empty : Amount(inputs.IndiaTaxCredited);
        _showingInputs = false;

        FormText = summary.FormNote is { } formNote ? Show(formNote) : string.Empty;
        FormYearText = summary.Rules is { } rules && rules.FormYear != rules.TaxYear
            ? "Line numbers follow the {0} form. The {1} forms come out around April {2}, and Argo Books updates the lines then."
                .TranslateFormat(rules.FormYear, rules.TaxYear, rules.To.Year.ToString(CultureInfo.InvariantCulture))
            : null;
        AuditText = summary.NeedsAudit
            ? summary.ReturnDue is { } due
                ? "Your accounts need a tax audit by a chartered accountant. The return is then due {0}.".TranslateFormat(LongDate(due))
                : "Your accounts need a tax audit by a chartered accountant.".Translate()
            : null;

        Problems.Clear();
        foreach (var problem in summary.Problems)
            Problems.Add(Show(problem));
        Notes.Clear();
        foreach (var note in summary.Notes)
            Notes.Add(Show(note));

        ShowSections(summary);
        ShowCategories(summary);
        ShowAdvanceTax(summary, inputs);
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(HasNotes));
        OnPropertyChanged(nameof(HasCategories));
        OnPropertyChanged(nameof(NoCategoriesText));
        OnPropertyChanged(nameof(HasAdvanceTaxRows));
        OnPropertyChanged(nameof(HasPayments));
        OnPropertyChanged(nameof(IsWaitingForRates));
        OnPropertyChanged(nameof(ShowsFigures));
        OnPropertyChanged(nameof(ShowsMissingRules));
        OnPropertyChanged(nameof(MissingRulesText));
        OnPropertyChanged(nameof(WaitingText));
        OnPropertyChanged(nameof(FooterText));
        OnPropertyChanged(nameof(CanDownload));
    }

    private void ShowSections(IndiaTaxReturn summary)
    {
        Sections.Clear();
        foreach (var section in summary.Sections)
        {
            var soFar = section.HasColumns && section.Lines.Any(l => l.SoFar.HasValue || (l.IsPending && summary.Running));
            var fullYear = section.HasColumns && section.Lines.Any(l => l.FullYear.HasValue || (l.IsPending && !summary.Running));
            Sections.Add(new IndiaTaxSectionViewModel
            {
                Title = section.Title.Translate(),
                SoFarHeading = soFar ? "So far".Translate() : string.Empty,
                FullYearHeading = fullYear ? (summary.Running ? "Full year, estimate".Translate() : "Full year".Translate()) : string.Empty,
                ShowsRegime = section.Kind == IndiaTaxSectionKind.Tax,
                Lines = section.Lines.Select(line => ShowLine(line, summary)).ToList(),
            });
        }
    }

    private IndiaTaxLineViewModel ShowLine(IndiaTaxLine line, IndiaTaxReturn summary)
    {
        var detail = line.Detail is { } text ? Show(text)
            : line.Sources.Count > 0 && line.Sources.Any(s => s.Name != line.Name.English)
                ? string.Join(", ", line.Sources.Select(s => s.Name.Translate()))
                : string.Empty;
        var editable = line.Input != IndiaTaxInput.None;
        var row = new IndiaTaxLineViewModel(line.Input, OnLineEdited)
        {
            Number = line.Number,
            Name = Show(line.Name),
            Detail = detail,
            SoFar = Figure(line.SoFar, line.IsPending && summary.Running),
            FullYear = Figure(line.FullYear, line.IsPending && !summary.Running),
            IsTotal = line.IsTotal,
            IsPending = line.IsPending,
            IsEditable = editable,
            EditColumn = summary.Running ? 2 : 3,
        };
        if (editable)
            row.ShowEdit(line.IsPending ? string.Empty : Amount(line.SoFar ?? line.FullYear ?? 0m));
        return row;
    }

    private static string Figure(decimal? amount, bool pending) =>
        pending ? "Pending".Translate() : amount is { } value ? Amount(value) : string.Empty;

    /// <summary>Saves a figure typed on a line: the depreciation from the tax schedule, or the cash in hand; an emptied box clears it.</summary>
    private void OnLineEdited(IndiaTaxLineViewModel line, string text)
    {
        var amount = ParseAmount(text);
        if (amount is null && !string.IsNullOrWhiteSpace(text))
        {
            Dispatcher.UIThread.Post(Rebuild);
            return;
        }
        var value = amount is { } typed ? Math.Max(Math.Round(typed, 2, MidpointRounding.AwayFromZero), 0m) : (decimal?)null;
        Dispatcher.UIThread.Post(() => ChangeInputs(inputs =>
        {
            if (line.Input == IndiaTaxInput.Depreciation)
                inputs.IndiaDepreciation = value;
            else
                inputs.IndiaCashInHand = value;
        }));
    }

    private void ShowCategories(IndiaTaxReturn summary)
    {
        if (!summary.Categories.Select(c => c.CategoryId).SequenceEqual(Categories.Select(r => r.CategoryId)))
        {
            Categories.Clear();
            foreach (var category in summary.Categories)
                Categories.Add(new TaxCategoryRowViewModel(category.CategoryId, _lineOptions, OnLineChosen));
        }

        foreach (var (row, category) in Categories.Zip(summary.Categories))
        {
            row.Name = category.Name;
            row.Amount = Rupees(category.Amount);
            row.ShowOption(_lineOptions.FirstOrDefault(o => o.Code == category.Line));
        }
    }

    private static List<TaxLineOption> OptionsFor()
    {
        var options = TaxLines.For(TaxForm.Itr3).Where(l => l.Pickable).Select(l => new TaxLineOption(l.Code, l.Number, l.Name.Translate())).ToList();
        options.Add(new TaxLineOption(TaxLines.LeftOut, string.Empty, "Leave out (not deductible)".Translate()));
        return options;
    }

    private void OnLineChosen(TaxCategoryRowViewModel row) => Dispatcher.UIThread.Post(() =>
    {
        if (!IsOpen || !Categories.Contains(row) || row.SelectedOption is not { } option || _company() is not { } data)
            return;
        StoreGuesses(data);
        SetLine(data, row.CategoryId, option.Code);
        App.CompanyManager?.MarkChangedWithoutUndo();
        Rebuild();
    });

    /// <summary>Saves the guessed lines on show as choices, so what the owner has seen stays put if the guesses ever change.</summary>
    private void StoreGuesses(CompanyData data)
    {
        foreach (var row in _summary?.Categories ?? [])
        {
            if (row is { Guessed: true, Line: { } line })
                SetLine(data, row.CategoryId, line);
        }
    }

    private static void SetLine(CompanyData data, string categoryId, string line)
    {
        if (data.TaxCategoryLines.FirstOrDefault(l => l.Form == TaxForm.Itr3 && l.CategoryId == categoryId) is { } choice)
            choice.Line = line;
        else
            data.TaxCategoryLines.Add(new TaxCategoryLine { CategoryId = categoryId, Form = TaxForm.Itr3, Line = line });
    }

    private void ShowAdvanceTax(IndiaTaxReturn summary, TaxSummaryYear inputs)
    {
        var rules = summary.Rules;
        AdvanceTaxRows.Clear();
        foreach (var instalment in summary.Instalments)
        {
            AdvanceTaxRows.Add(new IndiaAdvanceTaxRowViewModel(
                ShortDate(instalment.Due),
                "{0} ({1})".TranslateFormat(Amount(instalment.PayByThen), IndiaIncomeTax.Percent(instalment.Percent)),
                Amount(instalment.Paid),
                Amount(instalment.StillToPay)));
        }

        Payments.Clear();
        foreach (var payment in inputs.AdvanceTaxPayments.OrderBy(p => p.Date))
        {
            Payments.Add(new IndiaAdvanceTaxPaymentViewModel(
                "{0}: {1}, BSR code {2}, challan no. {3}".TranslateFormat(ShortDate(payment.Date), Rupees(payment.Amount), payment.BsrCode, payment.ChallanNumber),
                () => RemovePayment(payment)));
        }

        ChallanText = rules == null ? string.Empty : string.Format(rules.Challan.Translate(), summary.YearName);
        var threshold = rules?.AdvanceTax.Threshold ?? 0m;
        AdvanceTaxIntro = summary.Tax is not { } tax
            ? "Enter the depreciation on the Summary tab to work out the tax for {0}.".TranslateFormat(summary.YearName)
            : !summary.AdvanceTaxDue
                ? (summary.Running ? "You'll owe about {0} for {1}. That's under {2}, so no advance tax is due: pay it with your return."
                    : "Your tax for {1} is {0}. That's under {2}, so no advance tax was due.")
                    .TranslateFormat(Rupees(tax.Total - summary.TaxCredited), summary.YearName, Rupees(threshold))
                : summary.Instalments.Count == 1
                    ? (summary.Running ? "You'll owe about {0} for {1}. That's over {2}, so it's paid during the year. With the presumptive scheme you can pay it all by {3}."
                        : "Your tax for {1} is {0}. That's over {2}, so it was due during the year. With the presumptive scheme it could all be paid by {3}.")
                        .TranslateFormat(Rupees(tax.Total - summary.TaxCredited), summary.YearName, Rupees(threshold), LongDate(summary.Instalments[0].Due))
                    : (summary.Running ? "You'll owe about {0} for {1}. That's over {2}, so it's paid in four instalments during the year."
                        : "Your tax for {1} is {0}. That's over {2}, so it was due in four instalments during the year.")
                        .TranslateFormat(Rupees(tax.Total - summary.TaxCredited), summary.YearName, Rupees(threshold));
    }

    #endregion

    #region Download

    /// <summary>Saves the year's figures as a PDF to keep or hand to a chartered accountant.</summary>
    [RelayCommand]
    private async Task DownloadPdfAsync()
    {
        if (!CanDownload || _summary is not { } summary || _company() is not { } data || SelectedYear is not { } year)
            return;

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;

        try
        {
            var pdf = ForPdf(summary, TaxSummaryService.InputsFor(data, year));
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the tax return summary".Translate(),
                SuggestedFileName = TaxSummaryPdfRenderer.FileName(pdf),
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });
            if (file == null)
                return;

            var company = data.Settings.Company;
            var bytes = await Task.Run(() => TaxSummaryPdfRenderer.Render(pdf, company));
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.TaxSummaryDownloaded);
            StatusMessage = "Saved {0}.".TranslateFormat(file.Name);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "TaxReturn.IndiaSummaryPdf");
            StatusMessage = "Could not save the PDF: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    /// <summary>The summary as the PDF renderer takes it: each line's figure for the year, the year's own once it has ended, else the figure so far.</summary>
    public static TaxSummary ForPdf(IndiaTaxReturn summary, TaxSummaryYear inputs)
    {
        var sections = summary.Sections.Select(section => new TaxSummarySection(section.Title, section.Lines.Select(line =>
            new TaxSummaryLine(
                new TaxLine(line.Code, line.Number, Show(line.Name), line.IsTotal ? TaxLineKind.Total : TaxLineKind.Income, false),
                section.Kind == IndiaTaxSectionKind.Tax || !summary.Running ? line.FullYear ?? line.SoFar : line.SoFar ?? line.FullYear,
                line.Detail is { } detail ? Show(detail) : null,
                line.Sources)).ToList())).ToList();
        return new TaxSummary(summary.Form, summary.Year, IndiaIncomeTax.Currency, false, sections, [], summary.Notes.Select(Show).ToList(), [],
            inputs, false, false, summary.Tax?.Income ?? 0m);
    }

    #endregion

    #region Writing figures

    /// <summary>A note in the current language, with amounts in whole rupees and dates written out.</summary>
    public static string Show(DueText text)
    {
        var translated = text.English.Translate();
        return text.Args.Length == 0 ? translated : string.Format(translated, text.Args.Select(ShowArg).ToArray());
    }

    private static object ShowArg(object arg) => arg switch
    {
        DueText text => Show(text),
        DateTime date => LongDate(date),
        decimal amount => Rupees(amount),
        _ => arg,
    };

    /// <summary>An amount in a column whose heading says it is in rupees: 1,78,94,400.00.</summary>
    public static string Amount(decimal amount) => MoneyFormat.Number(amount, IndiaIncomeTax.Currency);

    /// <summary>A rupee amount in whole rupees: ₹1,12,320.</summary>
    public static string Rupees(decimal amount) => MoneyFormat.Format(amount, IndiaIncomeTax.Currency, "₹", 0);

    public static string LongDate(DateTime date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>A date in the company's chosen date format.</summary>
    public static string ShortDate(DateTime date) => DateFormatService.Format(date);

    /// <summary>A typed rupee amount, which may have lakh or thousand grouping and a rupee sign, or null when it isn't a number.</summary>
    public static decimal? ParseAmount(string? text)
    {
        var cleaned = (text ?? string.Empty).Replace("₹", string.Empty).Replace(",", string.Empty).Trim();
        return cleaned.Length > 0 && decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : null;
    }

    #endregion
}

/// <summary>One part of India's summary, with its column headings and lines.</summary>
public sealed class IndiaTaxSectionViewModel
{
    public string Title { get; init; } = string.Empty;

    public string SoFarHeading { get; init; } = string.Empty;

    public string FullYearHeading { get; init; } = string.Empty;

    public bool HasHeadings => SoFarHeading.Length > 0 || FullYearHeading.Length > 0;

    /// <summary>Whether the section carries the tax regime choice beside its title.</summary>
    public bool ShowsRegime { get; init; }

    public IReadOnlyList<IndiaTaxLineViewModel> Lines { get; init; } = [];
}

/// <summary>One line of India's summary; the depreciation and cash in hand lines take a typed figure.</summary>
public partial class IndiaTaxLineViewModel(IndiaTaxInput input, Action<IndiaTaxLineViewModel, string> edited) : ObservableObject
{
    private bool _showingEdit;

    public IndiaTaxInput Input { get; } = input;

    public string Number { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public bool HasDetail => Detail.Length > 0;

    public string SoFar { get; init; } = string.Empty;

    public string FullYear { get; init; } = string.Empty;

    public bool IsTotal { get; init; }

    public bool IsPending { get; init; }

    public bool IsEditable { get; init; }

    public bool ShowsFigures => !IsEditable;

    /// <summary>The grid column the typed figure sits in: the so-far column while the year runs, else the full-year one.</summary>
    public int EditColumn { get; init; } = 2;

    [ObservableProperty]
    private string _editText = string.Empty;

    partial void OnEditTextChanged(string value)
    {
        if (!_showingEdit)
            edited(this, value);
    }

    public void ShowEdit(string text)
    {
        _showingEdit = true;
        EditText = text;
        _showingEdit = false;
    }
}

/// <summary>One advance tax date with what is due, paid and still to pay by then.</summary>
public sealed record IndiaAdvanceTaxRowViewModel(string Due, string PayByThen, string Paid, string StillToPay);

/// <summary>A recorded advance tax payment, which can be taken off if it was entered by mistake.</summary>
public sealed partial class IndiaAdvanceTaxPaymentViewModel(string text, Action remove) : ObservableObject
{
    public string Text { get; } = text;

    [RelayCommand]
    private void Remove() => remove();
}
