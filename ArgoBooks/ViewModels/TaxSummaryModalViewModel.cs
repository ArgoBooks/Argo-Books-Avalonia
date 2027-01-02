using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Services;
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

/// <summary>A tax year's income and expenses on the lines of the company's tax form, ready to type into tax software.</summary>
public partial class TaxSummaryModalViewModel : ViewModelBase
{
    /// <summary>The form the shown year is on, which for a UK business can change with the year's turnover.</summary>
    private TaxForm? _form;
    private TaxSummary? _summary;
    private List<int> _activeYears = [];
    private List<TaxLineOption> _lineOptions = [];

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>What the window covers and who the form is for.</summary>
    [ObservableProperty]
    private string _introText = string.Empty;

    /// <summary>Set when the business files a return the summary doesn't cover, in place of the form's figures.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasForm))]
    private string? _otherReturnText;

    /// <summary>A line about who the form is for, such as a partner's share, when the business type calls for one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFormNote))]
    private string? _formNote;

    /// <summary>Which of the UK's self-employment pages the year is on, and why.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPagesText))]
    private string? _pagesText;

    public bool HasForm => OtherReturnText == null;

    public bool HasFormNote => !string.IsNullOrEmpty(FormNote);

    public bool HasPagesText => !string.IsNullOrEmpty(PagesText);

    public static string IntroFor(TaxForm form) => form switch
    {
        TaxForm.T2125 => "Your business income and expenses on the lines of form T2125. For sole proprietors and partners. A corporation files a T2 instead.".Translate(),
        TaxForm.SA103S or TaxForm.SA103F => "Your business income and expenses on the boxes of the Self Assessment self-employment pages. For sole traders. A partnership, LLP or limited company files another return.".Translate(),
        TaxForm.BpiSchedule => "Your business income and expenses on the labels of the business and professional items schedule (item P8). For sole traders. A partnership, company or trust lodges its own return.".Translate(),
        TaxForm.IR3B => "Your business income and expenses on the boxes of the IR3B schedule of business income, which goes with your IR3. For sole traders. A partnership, look-through company, company or trust files another return.".Translate(),
        TaxForm.Form11 => "Your business income and expenses on the extracts from accounts of Form 11, with the adjustments and capital allowances. For sole traders. A partnership or company files another return.".Translate(),
        _ => "Your business income and expenses on the lines of Schedule C. For sole proprietors and single-member LLCs.".Translate()
    };

    /// <summary>The line naming the UK pages the year is on and why, or null for any other form.</summary>
    public static string? PagesTextFor(TaxSummary summary)
    {
        string limit = "£90,000";
        return summary.Form switch
        {
            TaxForm.SA103S => "Your turnover for {0} is under {1}, so this is the short version of the self-employment pages (SA103S).".TranslateFormat(summary.YearName, limit),
            TaxForm.SA103F => "Your turnover for {0} is {1} or more, so this is the full version of the self-employment pages (SA103F).".TranslateFormat(summary.YearName, limit),
            _ => null
        };
    }

    public static string OtherReturnNote(OtherTaxReturn? other) => other switch
    {
        OtherTaxReturn.CanadianCorporation => "Corporations report their income on a corporate tax return (T2), which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.CanadianCoOperative => "Co-operatives report their income on a corporate tax return (T2), which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.CanadianNonProfit => "Non-profits file a T1044 information return, or a T3010 if they are a registered charity. Argo Books doesn't prepare these, but your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.UsPartnership => "Partnerships report their income on Form 1065, which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.UsSCorporation => "S corporations report their income on Form 1120-S, which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.UsCCorporation => "C corporations report their income on Form 1120, which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.UsNonProfit => "Non-profits report to the IRS on Form 990, which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.UkPartnership => "Partnerships and LLPs file a Partnership Tax Return (SA800), and each partner reports their share on the partnership pages (SA104) of their own return. Argo Books doesn't prepare these, but your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.UkLimitedCompany => "Limited companies report their income on a Company Tax Return (CT600), which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.UkCharity => "Charities file a Company Tax Return (CT600), or a Trust and Estate Tax Return (SA900) if they are a trust, when HMRC asks for one. Argo Books doesn't prepare these, but your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.AuPartnership => "Partnerships lodge a partnership tax return, and each partner reports their share on their own return. Argo Books doesn't prepare these, but your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.AuCompany => "Companies lodge a company tax return, which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.AuTrust => "Trusts lodge a trust tax return, which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.AuNonProfit => "Non-profits lodge a company tax return only if their income is taxable, and many lodge a yearly self-review return instead. Argo Books doesn't prepare these, but your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.NzPartnership => "Partnerships and look-through companies file an IR7, and each partner or owner reports their share on their own return. Argo Books doesn't prepare these, but your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.NzCompany => "Companies report their income on an IR4, which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.NzTrust => "Trusts report their income on an IR6, which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.NzNonProfit => "Non-profits file their own return, such as a club or society return (IR9), unless they are exempt as a registered charity. Argo Books doesn't prepare these, but your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.IePartnership => "Partnerships file a Form 1 (Firms), and each partner also files their own Form 11. Argo Books doesn't prepare these, but your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.IeCompany => "Companies report their income on a CT1, which Argo Books doesn't prepare. Your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.IeCharity => "Charities file their own return, such as a CT1 if they are a company, unless they are exempt. Argo Books doesn't prepare these, but your accountant can use the Income Statement.".Translate(),
        OtherTaxReturn.IndiaFirm => "Partnership firms and LLPs file ITR-5, which Argo Books doesn't prepare. Your chartered accountant can use the Income Statement and Balance Sheet.".Translate(),
        OtherTaxReturn.IndiaCompany => "Companies file ITR-6, which Argo Books doesn't prepare. Your chartered accountant can use the Income Statement and Balance Sheet.".Translate(),
        OtherTaxReturn.IndiaNonProfit => "Trusts and societies file ITR-7, which Argo Books doesn't prepare. Your chartered accountant can use the Income Statement and Balance Sheet.".Translate(),
        _ => string.Empty
    };

    public static string? FormNoteFor(TaxForm form, string? businessType) => form switch
    {
        TaxForm.T2125 when BusinessTypes.Is(businessType, CompanyInfo.Partnership) =>
            "Each partner reports their share of the profit on their own T2125.".Translate(),
        TaxForm.ScheduleC when BusinessTypes.Is(businessType, CompanyInfo.Llc) =>
            "This is for an LLC with one owner. An LLC with several owners files Form 1065 instead.".Translate(),
        _ => null
    };

    /// <summary>Nullable because the year list pushes null back while it is being refilled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedYearChoice), nameof(EmptyTitle), nameof(EmptyText), nameof(WaitingText), nameof(NoCategoriesText), nameof(FooterText))]
    private int? _selectedYear;

    public ObservableCollection<TaxYearChoice> AvailableYears { get; } = [];

    public TaxYearChoice? SelectedYearChoice
    {
        get => AvailableYears.FirstOrDefault(c => c.Year == SelectedYear);
        set => SelectedYear = value?.Year;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummaryTab), nameof(IsCategoriesTab))]
    private int _selectedTabIndex;

    public bool IsSummaryTab => SelectedTabIndex == 0;

    public bool IsCategoriesTab => SelectedTabIndex == 1;

    public ObservableCollection<TaxSummarySectionViewModel> Sections { get; } = [];

    /// <summary>One row per expense category with spending in the year, each with the line it goes on.</summary>
    public ObservableCollection<TaxCategoryRowViewModel> Categories { get; } = [];

    /// <summary>What stops the download, such as categories with no line or sales waiting for their exchange rates.</summary>
    public ObservableCollection<string> Problems { get; } = [];

    /// <summary>Worth knowing before filing, but not a reason to stop.</summary>
    public ObservableCollection<string> Notes { get; } = [];

    public bool HasProblems => Problems.Count > 0;

    public bool HasNotes => Notes.Count > 0;

    public bool HasCategories => Categories.Count > 0;

    /// <summary>Whether the year has sales or expenses; a company with none is offered the current year with nothing in it.</summary>
    public bool HasActivity => SelectedYear is { } year && _activeYears.Contains(year);

    public bool IsWaitingForRates => HasActivity && _summary is { NeedsRates: true };

    public bool ShowsFigures => HasActivity && _summary is { NeedsRates: false };

    public bool CanDownload => ShowsFigures && _summary is { CanDownload: true };

    public bool ShowsVehicle => ShowsFigures && _summary is { ShowsVehicle: true };

    public bool ShowsHomePercent => ShowsFigures && _summary is { ShowsHome: true } && _summary.Profile.Home != HomeClaim.SquareFeet;

    public bool ShowsSquareFeet => ShowsFigures && _summary?.Profile.Home == HomeClaim.SquareFeet;

    public bool ShowsStandardRate => ShowsFigures && _summary?.Profile.MileageRate is MileageRateSource.Irs or MileageRateSource.Published;

    /// <summary>The mileage rate box's label, in the words of the form's country.</summary>
    public string StandardRateText => _summary?.Profile.Country switch
    {
        "GB" => "Use the simplified expenses mileage rate".Translate(),
        "AU" => "Use the cents per kilometre method".Translate(),
        "NZ" => "Use IRD's kilometre rates".Translate(),
        _ => "Use the standard mileage rate".Translate()
    };

    public bool ShowsBusinessUse => ShowsVehicle || ShowsHomePercent || ShowsSquareFeet || ShowsStandardRate;

    /// <summary>Whether the vehicle share comes from the mileage log rather than a typed box.</summary>
    public bool UsesMileageLog => ShowsVehicle && _summary?.LogPercent is not null;

    public string MileageLogText => "{0}% from your mileage log".TranslateFormat(
        (_summary?.LogPercent ?? 0m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));

    public bool ShowsOpenMileage => ShowsFigures && _summary?.Mileage is { TripCount: > 0 };

    /// <summary>Set when the rates the year needs could not be fetched, so the window stops saying it is getting them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WaitingText))]
    private bool _ratesFailed;

    public string WaitingText => RatesFailed
        ? "Could not get the exchange rates for {0}. Check your internet connection, then open this window again.".TranslateFormat(YearShown)
        : "Getting exchange rates for {0}...".TranslateFormat(YearShown);

    public string EmptyTitle => "Nothing to show for {0}".TranslateFormat(YearShown);

    public string EmptyText => "Sales and expenses dated in {0} show here.".TranslateFormat(YearShown);

    public string NoCategoriesText => "Expense categories with spending in {0} show here.".TranslateFormat(YearShown);

    public string FooterText => "Enter these in your tax software with your {0} return.".TranslateFormat(YearShown);

    private string YearShown => YearName(SelectedYear ?? DateTime.Today.Year);

    private string YearName(int year) => _form is { } form ? TaxFormProfile.For(form).YearName(year) : year.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>The form's currency, and the books' currency when the amounts are converted from it.</summary>
    [ObservableProperty]
    private string _currencyText = string.Empty;

    /// <summary>Set while <see cref="AvailableYears"/> is being replaced.</summary>
    private bool _refillingYears;

    #region Business use

    [ObservableProperty]
    private decimal? _vehiclePercent;

    [ObservableProperty]
    private decimal? _homePercent;

    [ObservableProperty]
    private decimal? _homeSquareFeet;

    [ObservableProperty]
    private decimal? _businessSquareFeet;

    [ObservableProperty]
    private bool _useStandardMileageRate;

    /// <summary>Set while the window puts the stored values in the boxes, so they are not read back as typed.</summary>
    private bool _showingInputs;

    partial void OnVehiclePercentChanged(decimal? value) => InputTyped();

    partial void OnHomePercentChanged(decimal? value) => InputTyped();

    partial void OnHomeSquareFeetChanged(decimal? value) => InputTyped();

    partial void OnBusinessSquareFeetChanged(decimal? value) => InputTyped();

    partial void OnUseStandardMileageRateChanged(bool value)
    {
        // A check box has no focus change to wait for, so a click saves at once.
        if (!_showingInputs)
            Dispatcher.UIThread.Post(CommitInputs);
    }

    /// <summary>Closes the window, which records the edit, then shows the trips of the calendar year the business use comes from.</summary>
    [RelayCommand]
    private void OpenMileage()
    {
        int year = _summary?.Mileage?.Year ?? SelectedYear ?? DateTime.Today.Year;
        Close();
        App.NavigationService?.NavigateTo(PageNames.Mileage, year);
    }

    /// <summary>Waits until the box has finished handing over its text, so putting the kept value back reaches the box.</summary>
    private void InputTyped()
    {
        if (!_showingInputs)
            Dispatcher.UIThread.Post(CommitInputs);
    }

    private void ShowInputs(TaxSummaryYear inputs)
    {
        _showingInputs = true;
        VehiclePercent = inputs.VehiclePercent;
        HomePercent = inputs.HomePercent;
        HomeSquareFeet = inputs.HomeSquareFeet;
        BusinessSquareFeet = inputs.BusinessSquareFeet;
        UseStandardMileageRate = inputs.UseStandardMileageRate;
        _showingInputs = false;
    }

    /// <summary>Saves the business use boxes for the year, kept to a share between 0 and 100 and floor areas of 0 or more.</summary>
    private void CommitInputs()
    {
        // Closing with Escape hands over a box's text only as the window hides, and a value typed that late is dropped.
        if (!IsOpen || App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year)
            return;

        TaxSummaryYear inputs = TaxSummaryService.InputsFor(data, year);
        decimal vehicle = Within(VehiclePercent, inputs.VehiclePercent, 100m);
        decimal home = Within(HomePercent, inputs.HomePercent, 100m);
        decimal homeFeet = Within(HomeSquareFeet, inputs.HomeSquareFeet, decimal.MaxValue);
        decimal businessFeet = Within(BusinessSquareFeet, inputs.BusinessSquareFeet, decimal.MaxValue);

        if (vehicle == inputs.VehiclePercent && home == inputs.HomePercent
            && homeFeet == inputs.HomeSquareFeet && businessFeet == inputs.BusinessSquareFeet
            && UseStandardMileageRate == inputs.UseStandardMileageRate)
        {
            ShowInputs(inputs);
            return;
        }

        // A year with nothing stored gets a copy of the earlier year's values, which is only kept once something in it changes.
        if (!data.TaxSummaryYears.Contains(inputs))
            data.TaxSummaryYears.Add(inputs);

        inputs.VehiclePercent = vehicle;
        inputs.HomePercent = home;
        inputs.HomeSquareFeet = homeFeet;
        inputs.BusinessSquareFeet = businessFeet;
        inputs.UseStandardMileageRate = UseStandardMileageRate;
        App.CompanyManager?.MarkChangedWithoutUndo();

        Rebuild();
    }

    /// <summary>An emptied box keeps the stored value.</summary>
    private static decimal Within(decimal? typed, decimal stored, decimal max) =>
        typed is { } value ? Math.Clamp(Math.Round(value, 2, MidpointRounding.AwayFromZero), 0m, max) : stored;

    #endregion

    #region Opening and closing

    /// <summary>Opens the window on the newest tax year that has ended, or on a note naming the return a business that doesn't file the form uses.</summary>
    public void Open()
    {
        if (App.CompanyManager?.CompanyData is not { } data || !TaxSummaryService.HasSummary(data))
            return;

        if (IndiaIncomeTax.IsIndia(data))
        {
            App.IndiaTaxSummaryModalViewModel?.Open();
            return;
        }

        if (TaxSummaryService.FormFor(data) is not { } form)
        {
            _form = null;
            OtherReturnText = OtherReturnNote(TaxSummaryService.OtherReturnFor(data));
            FormNote = null;
            PagesText = null;
            Refresh();
            IsOpen = true;
            return;
        }

        _form = form;
        OtherReturnText = null;
        FormNote = FormNoteFor(form, data.Settings.Company.BusinessType);
        PagesText = null;
        IntroText = IntroFor(form);
        string formCurrency = TaxFormProfile.For(form).Currency;
        string booksCurrency = data.Settings.Localization.Currency;
        CurrencyText = string.Equals(booksCurrency, formCurrency, StringComparison.OrdinalIgnoreCase)
            ? "Amounts in {0}.".TranslateFormat(formCurrency)
            : "Amounts in {0}, converted from your books in {1} at each day's rate.".TranslateFormat(formCurrency, booksCurrency);
        _lineOptions = OptionsFor(form);
        _activeYears = TaxSummaryService.Years(data);
        StatusMessage = string.Empty;
        RatesFailed = false;
        SelectedTabIndex = 0;
        Sections.Clear();
        Categories.Clear();

        _refillingYears = true;
        AvailableYears.Clear();

        foreach (int year in _activeYears)
        {
            AvailableYears.Add(new TaxYearChoice(year, YearName(year)));
        }

        if (AvailableYears.Count == 0)
        {
            int current = TaxSummaryService.CurrentYear(data);
            AvailableYears.Add(new TaxYearChoice(current, YearName(current)));
        }

        _stateOnOpen = StoredState(data);
        _historyOnOpen = HistoryFields.CaptureTaxSummary(data);

        // Reselect before lifting the guard, so the refill produces one rebuild here rather than one from the setter as well.
        SelectedYear = null;
        SelectedYear = AvailableYears.FirstOrDefault(y => y.Year < TaxSummaryService.CurrentYear(data), AvailableYears[0]).Year;
        _refillingYears = false;

        if (App.PendingConversionService is { } conversions)
        {
            conversions.PendingConversionsProcessed -= OnPendingConversionsProcessed;
            conversions.PendingConversionsProcessed += OnPendingConversionsProcessed;
        }

        Rebuild();
        IsOpen = true;
        _ = FetchRatesAsync();
    }

    [RelayCommand]
    private void Close()
    {
        if (App.PendingConversionService is { } conversions)
            conversions.PendingConversionsProcessed -= OnPendingConversionsProcessed;

        RecordEdit();
        IsOpen = false;
    }

    partial void OnSelectedYearChanged(int? value)
    {
        // Ignore the transient null the ComboBox reports while the year list is being refilled.
        if (value.HasValue && !_refillingYears)
        {
            RatesFailed = false;
            Sections.Clear();
            Categories.Clear();
            Rebuild();
            _ = FetchRatesAsync();
        }
    }

    /// <summary>Fetches every exchange rate the year's figures convert at, then shows the figures again.</summary>
    private async Task FetchRatesAsync()
    {
        try
        {
            if (App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year)
                return;

            if (ExchangeRateService.Instance is { } rates && TaxSummaryService.RateDates(data, year) is { Count: > 0 } dates)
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
            App.ErrorLogger?.LogWarning($"Could not fetch exchange rates for the tax return summary: {ex.Message}", "ExchangeRate");
        }
    }

    /// <summary>Sales and expenses that were waiting for their own conversion count once it is done, which also means the connection is back.</summary>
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

    #region Undo

    /// <summary>The category lines and business use values as stored, for comparing what a visit to this window changed.</summary>
    private sealed record StoredChoices(
        List<(string CategoryId, TaxForm Form, string Line)> Lines,
        List<(int Year, decimal Vehicle, decimal Home, decimal HomeFeet, decimal BusinessFeet, bool StandardRate)> Years)
    {
        public bool SameAs(StoredChoices other) => Lines.SequenceEqual(other.Lines) && Years.SequenceEqual(other.Years);
    }

    private StoredChoices? _stateOnOpen;
    private HistoryFields.TaxSummaryState? _historyOnOpen;

    private static StoredChoices StoredState(CompanyData data) => new(
        data.TaxCategoryLines.Select(l => (l.CategoryId, l.Form, l.Line)).ToList(),
        data.TaxSummaryYears.Select(y => (y.Year, y.VehiclePercent, y.HomePercent, y.HomeSquareFeet, y.BusinessSquareFeet, y.UseStandardMileageRate)).ToList());

    /// <summary>One undo entry for the whole visit, since every line and box saves as soon as it changes.</summary>
    private void RecordEdit()
    {
        if (_stateOnOpen is not { } before || App.CompanyManager?.CompanyData is not { } data)
            return;

        StoredChoices after = StoredState(data);
        _stateOnOpen = null;

        if (after.SameAs(before))
            return;

        void Apply(StoredChoices state)
        {
            data.TaxCategoryLines.Clear();
            data.TaxCategoryLines.AddRange(state.Lines.Select(l => new TaxCategoryLine
            {
                CategoryId = l.CategoryId,
                Form = l.Form,
                Line = l.Line,
            }));

            data.TaxSummaryYears.Clear();
            data.TaxSummaryYears.AddRange(state.Years.Select(y => new TaxSummaryYear
            {
                Year = y.Year,
                VehiclePercent = y.Vehicle,
                HomePercent = y.Home,
                HomeSquareFeet = y.HomeFeet,
                BusinessSquareFeet = y.BusinessFeet,
                UseStandardMileageRate = y.StandardRate,
            }));

            App.CompanyManager?.MarkAsChanged();
        }

        if (_historyOnOpen is { } history)
            HistoryFields.NoteTaxSummary(history, data, india: false);
        _historyOnOpen = null;
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Edit tax return summary",
            () => Apply(before),
            () => Apply(after)));
    }

    #endregion

    #region Figures

    private void Rebuild()
    {
        StatusMessage = string.Empty;

        if (App.CompanyManager?.CompanyData is not { } data || _form == null || SelectedYear is not { } year
            || TaxSummaryService.Build(data, year) is not { } summary)
        {
            _summary = null;
            PagesText = null;
            Problems.Clear();
            Notes.Clear();
            Sections.Clear();
            Categories.Clear();
            Refresh();
            return;
        }

        _summary = summary;
        // A UK year can be on the other pages from the last one shown, whose lines the category rows offer.
        if (summary.Form != _form)
        {
            _form = summary.Form;
            _lineOptions = OptionsFor(summary.Form);
            Categories.Clear();
        }
        PagesText = summary.NeedsRates || !HasActivity ? null : PagesTextFor(summary);

        Problems.Clear();
        foreach (string problem in summary.Problems)
        {
            Problems.Add(problem);
        }

        Notes.Clear();
        foreach (string note in summary.Notes)
        {
            Notes.Add(note);
        }

        ShowSections(summary);
        ShowCategories(summary);
        ShowInputs(summary.Inputs);
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(HasNotes));
        OnPropertyChanged(nameof(HasCategories));
        OnPropertyChanged(nameof(HasActivity));
        OnPropertyChanged(nameof(IsWaitingForRates));
        OnPropertyChanged(nameof(ShowsFigures));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(ShowsVehicle));
        OnPropertyChanged(nameof(ShowsHomePercent));
        OnPropertyChanged(nameof(ShowsSquareFeet));
        OnPropertyChanged(nameof(ShowsStandardRate));
        OnPropertyChanged(nameof(StandardRateText));
        OnPropertyChanged(nameof(ShowsBusinessUse));
        OnPropertyChanged(nameof(UsesMileageLog));
        OnPropertyChanged(nameof(MileageLogText));
        OnPropertyChanged(nameof(ShowsOpenMileage));
    }

    private void ShowSections(TaxSummary summary)
    {
        // Lines stay open across a rebuild, so changing a box or a category's line doesn't fold away what was being read.
        HashSet<string> open = Sections.SelectMany(s => s.Lines).Where(l => l.IsExpanded).Select(l => l.Code).ToHashSet();

        Sections.Clear();
        foreach (TaxSummarySection section in summary.Sections)
        {
            Sections.Add(new TaxSummarySectionViewModel(section.Title,
                section.Lines.Select(l => ShowLine(l, summary.Currency, open)).ToList()));
        }
    }

    private static TaxSummaryLineViewModel ShowLine(TaxSummaryLine line, string currency, HashSet<string> open)
    {
        List<TaxSummarySourceRow> sources = line.Sources
            .Select(s => new TaxSummarySourceRow(s.Name, CurrencyInfo.FormatAmount(s.Amount, currency)))
            .ToList();

        return new TaxSummaryLineViewModel(
            line.Line.Code, line.Line.Number, line.Line.Name, line.Detail ?? string.Empty,
            line.Amount is { } amount ? CurrencyInfo.FormatAmount(amount, currency) : "Pending".Translate(),
            line.Amount is null, line.Line.Kind == TaxLineKind.Total, sources)
        {
            IsExpanded = sources.Count > 0 && open.Contains(line.Line.Code)
        };
    }

    private void ShowCategories(TaxSummary summary)
    {
        // Rows are kept while the categories are the same, so a rebuild leaves the line list being used open and focused.
        if (!summary.Categories.Select(c => c.CategoryId).SequenceEqual(Categories.Select(r => r.CategoryId)))
        {
            Categories.Clear();
            foreach (TaxCategoryRow category in summary.Categories)
            {
                Categories.Add(new TaxCategoryRowViewModel(category.CategoryId, _lineOptions, OnLineChosen));
            }
        }

        foreach (var (row, category) in Categories.Zip(summary.Categories))
        {
            row.Name = category.Name;
            row.Amount = CurrencyInfo.FormatAmount(category.Amount, summary.Currency);
            row.ShowOption(_lineOptions.FirstOrDefault(o => o.Code == category.Line));
        }
    }

    #endregion

    #region Category lines

    /// <summary>The form's lines a category can go on, in the form's order, then the choice to leave it out.</summary>
    private static List<TaxLineOption> OptionsFor(TaxForm form)
    {
        List<TaxLineOption> options = TaxLines.For(form)
            .Where(l => l.Pickable)
            .Select(l => new TaxLineOption(l.Code, l.Number,
                form == TaxForm.T2125 && l.Kind == TaxLineKind.Home ? "Business-use-of-home (Part 7)".Translate() : l.Name))
            .ToList();

        options.Add(new TaxLineOption(TaxLines.LeftOut, string.Empty, "Leave out (not deductible)".Translate()));
        return options;
    }

    /// <summary>Waits until the list has finished handing over its choice, since the rebuild that follows updates every row.</summary>
    private void OnLineChosen(TaxCategoryRowViewModel row) => Dispatcher.UIThread.Post(() => StoreLine(row));

    private void StoreLine(TaxCategoryRowViewModel row)
    {
        if (!IsOpen || !Categories.Contains(row) || row.SelectedOption is not { } option
            || App.CompanyManager?.CompanyData is not { } data || _form is not { } form)
            return;

        StoreGuesses(data, form);
        SetLine(data, form, row.CategoryId, option.Code);
        App.CompanyManager?.MarkChangedWithoutUndo();

        Rebuild();
    }

    /// <summary>Saves the guessed lines on show as choices, so what the user has seen stays put if the guesses ever change.</summary>
    private void StoreGuesses(CompanyData data, TaxForm form)
    {
        foreach (TaxCategoryRow row in _summary?.Categories ?? [])
        {
            if (row is { Guessed: true, Line: { } line })
                SetLine(data, form, row.CategoryId, line);
        }
    }

    /// <summary>Stores the choice under the form the profile keeps choices for, so the UK's short and full pages share them.</summary>
    private static void SetLine(CompanyData data, TaxForm form, string categoryId, string line)
    {
        TaxForm stored = TaxFormProfile.For(form).ChoiceForm;
        if (data.TaxCategoryLines.FirstOrDefault(l => l.Form == stored && l.CategoryId == categoryId) is { } choice)
            choice.Line = line;
        else
            data.TaxCategoryLines.Add(new TaxCategoryLine { CategoryId = categoryId, Form = stored, Line = line });
    }

    #endregion

    #region Download

    /// <summary>Saves the year's figures as a PDF worksheet to keep or hand to an accountant.</summary>
    [RelayCommand]
    private async Task DownloadPdfAsync()
    {
        if (!CanDownload || _summary is not { } summary || _form is not { } form
            || App.CompanyManager?.CompanyData is not { } data)
            return;

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;

        try
        {
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the tax return summary".Translate(),
                SuggestedFileName = TaxSummaryPdfRenderer.FileName(summary),
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });

            if (file == null)
                return;

            var company = data.Settings.Company;
            byte[] bytes = await Task.Run(() => TaxSummaryPdfRenderer.Render(summary, company));
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);

            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.TaxSummaryDownloaded);

            if (summary.Categories.Any(c => c.Guessed))
            {
                StoreGuesses(data, form);
                App.CompanyManager?.MarkChangedWithoutUndo();
                Rebuild();
            }

            StatusMessage = "Saved {0}.".TranslateFormat(file.Name);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "TaxReturn.SummaryPdf");
            StatusMessage = "Could not save the PDF: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    #endregion
}

/// <summary>One part of the summary, such as Income or Expenses, with its lines.</summary>
public sealed class TaxSummarySectionViewModel(string title, IReadOnlyList<TaxSummaryLineViewModel> lines)
{
    public string Title { get; } = title;

    public IReadOnlyList<TaxSummaryLineViewModel> Lines { get; } = lines;
}

/// <summary>A category, pay runs or an asset that makes up part of a line.</summary>
public sealed record TaxSummarySourceRow(string Name, string Amount);

/// <summary>One form line in the summary, which opens to show what makes it up.</summary>
public partial class TaxSummaryLineViewModel(
    string code, string number, string name, string detail, string amount,
    bool isPending, bool isTotal, IReadOnlyList<TaxSummarySourceRow> sources) : ObservableObject
{
    public string Code { get; } = code;

    public string Number { get; } = number;

    public string Name { get; } = name;

    public string Detail { get; } = detail;

    public string Amount { get; } = amount;

    /// <summary>Whether part of the amount is still waiting for an exchange rate or a stock cost.</summary>
    public bool IsPending { get; } = isPending;

    public bool IsTotal { get; } = isTotal;

    public IReadOnlyList<TaxSummarySourceRow> Sources { get; } = sources;

    public bool HasSources => Sources.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsOpen), nameof(ShowsClosed))]
    private bool _isExpanded;

    public bool ShowsOpen => HasSources && IsExpanded;

    public bool ShowsClosed => HasSources && !IsExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = HasSources && !IsExpanded;
}

/// <summary>A line a category can be put on, or the choice to leave it out.</summary>
public sealed record TaxLineOption(string Code, string Number, string Name);

/// <summary>A tax year in the year list, named as its return names it.</summary>
public sealed record TaxYearChoice(int Year, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One expense category on the Categories tab, with the line it goes on.</summary>
public partial class TaxCategoryRowViewModel(
    string categoryId, IReadOnlyList<TaxLineOption> options, Action<TaxCategoryRowViewModel> lineChosen) : ObservableObject
{
    /// <summary>Set while the window shows the stored or guessed line, so it is not read back as chosen.</summary>
    private bool _showingOption;

    public string CategoryId { get; } = categoryId;

    public IReadOnlyList<TaxLineOption> Options { get; } = options;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _amount = string.Empty;

    [ObservableProperty]
    private TaxLineOption? _selectedOption;

    partial void OnSelectedOptionChanged(TaxLineOption? value)
    {
        if (!_showingOption)
            lineChosen(this);
    }

    public void ShowOption(TaxLineOption? option)
    {
        _showingOption = true;
        SelectedOption = option;
        _showingOption = false;
    }
}
