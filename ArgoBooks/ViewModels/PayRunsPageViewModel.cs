using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.Utilities;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Pay runs page: the history of payrolls, and the entry point to running
/// a new one.
///
/// Voided runs stay in the list. A pay stub may already be in someone's hands, so the record
/// has to survive the correction.
/// </summary>
public partial class PayRunsPageViewModel : SortablePageViewModelBase
{
    private readonly List<PayRun> _all = [];
    private readonly PayrollService _payroll = new();

    public PayRunsTableColumnWidths ColumnWidths => App.PayRunsColumnWidths;

    public ObservableCollection<PayRunDisplayItem> PayRuns { get; } = [];

    #region Statistics

    [ObservableProperty]
    private string _yearToDateGross = "$0";

    [ObservableProperty]
    private string _yearToDateRemittance = "$0";

    [ObservableProperty]
    private int _approvedCount;

    /// <summary>
    /// What has to reach CRA next, and the label saying by when.
    ///
    /// Separate from the year-to-date figure beside it because they answer different questions.
    /// The running total says how much payroll has passed through; this one is the amount to
    /// send and the date to send it, which is the only one anybody has to act on.
    ///
    /// It cannot know whether the payment has been made, so it keeps showing the figure all
    /// month and then rolls on to the next deadline. That is deliberate: recording remittances
    /// would be a new thing to keep up to date, and one kept badly is worse than none.
    /// </summary>
    [ObservableProperty]
    private string _remittanceDue = "$0";

    [ObservableProperty]
    private string _remittanceDueLabel = "Due to CRA";

    /// <summary>
    /// What goes to Revenu Quebec for the same pay dates, when there is any. A separate payment
    /// to a separate agency, so it is named under the CRA figure rather than added to it, and it
    /// carries no date: Revenu Quebec assigns its own schedule, which this app does not record.
    /// </summary>
    [ObservableProperty]
    private string? _remittanceDueQuebec;

    /// <summary>
    /// Which CRA schedule the date above was worked out from, as a tooltip.
    ///
    /// Worth saying out loud rather than leaving as an assumption. The date is right for a
    /// regular remitter and weeks late for an accelerated one, and the only person who can tell
    /// the difference is the employer, who was told by CRA.
    /// </summary>
    [ObservableProperty]
    private string _remittanceScheduleHint = string.Empty;

    /// <summary>Whether any pay run paid by today still has a remittance with no payment recorded for it.</summary>
    [ObservableProperty]
    private bool _hasRemittanceOwing;

    /// <summary>The bodies an India company still owes, such as "PF, ESI, PT".</summary>
    [ObservableProperty]
    private string _owedToGovernmentFor = string.Empty;

    /// <summary>Who the next India payment goes to and by when, such as "PF and ESI by 15 Jan".</summary>
    [ObservableProperty]
    private string _dueNextFor = string.Empty;

    #endregion

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    partial void OnSearchQueryChanged(string value) => Filter();

    #region Premium

    /// <summary>
    /// Running payroll needs the payroll plan. Two CRA rate updates a year with hard deadlines is a recurring
    /// maintenance cost, so it sits against recurring revenue. Past runs, slips and filings stay open without it.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTeaser))]
    [NotifyPropertyChangedFor(nameof(ShowPayrollUpgradePrompt))]
    private bool _hasPayroll;

    /// <summary>
    /// Covers the page with the upgrade card over sample figures, but only when there are no real pay runs, so someone with past runs keeps a usable list and sees the banner instead.
    /// </summary>
    public bool ShowTeaser => !HasPayroll && _all.Count == 0;

    /// <summary>The quieter prompt for a lapsed subscriber, whose real runs stay reachable.</summary>
    public bool ShowPayrollUpgradePrompt => !HasPayroll && _all.Count > 0;

    /// <summary>Swapping the plan swaps the page between the sample figures and the real ones.</summary>
    partial void OnHasPayrollChanged(bool value) => Load();

    /// <summary>Raised when the upgrade prompt is clicked, so the shell can open the modal.</summary>
    public event EventHandler? UpgradeRequested;

    /// <summary>True for the Canadian payroll plan in a company outside Canada, which needs its own message rather than the general one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PayrollUpgradeTitle))]
    private bool _planCoversCanadaOnly;

    public string PayrollUpgradeTitle => PlanCoversCanadaOnly
        ? UpgradeModalViewModel.CanadaOnlyNoteFor(PayrollAccess.CountryFor(App.CompanyManager?.CompanyData))
        : "Running payroll needs Premium with payroll".Translate();

    [RelayCommand]
    private void Upgrade() => UpgradeRequested?.Invoke(this, EventArgs.Empty);

    #endregion

    public PayRunsPageViewModel()
    {
        Load();

        if (App.PayRunModalsViewModel is { } modals)
        {
            modals.PayRunChanged += OnPayRunChanged;
        }

        if (App.UsRemittanceModalViewModel is { } remittances)
        {
            remittances.Recorded += OnPayRunChanged;
        }

        if (App.IndiaPayRunModalViewModel is { } india)
        {
            india.PayRunChanged += OnPayRunChanged;
        }

        if (App.IndiaRemittanceModalViewModel is { } indiaPayments)
        {
            indiaPayments.Recorded += OnPayRunChanged;
        }

        if (App.IndiaFinalSettlementModalViewModel is { } settlement)
        {
            settlement.SettlementChanged += OnPayRunChanged;
        }

        if (App.IndiaBonusGratuityModalViewModel is { } bonus)
        {
            bonus.PayRunChanged += OnPayRunChanged;
        }

        if (App.ZaPayrollHub is { } za)
        {
            za.Changed += OnPayRunChanged;
        }

        if (App.SgPayrollHub is { } sg)
        {
            sg.Changed += OnPayRunChanged;
        }

        if (App.IePayrollHub is { } ie)
        {
            ie.Changed += OnPayRunChanged;
        }

        if (App.CoPayrollHub is { } co)
        {
            co.Changed += OnPayRunChanged;
        }

        App.PlanStatusChanged += OnPlanStatusChanged;
    }

    public override void Cleanup()
    {
        base.Cleanup();

        if (App.PayRunModalsViewModel is { } modals)
        {
            modals.PayRunChanged -= OnPayRunChanged;
        }

        if (App.UsRemittanceModalViewModel is { } remittances)
        {
            remittances.Recorded -= OnPayRunChanged;
        }

        if (App.IndiaPayRunModalViewModel is { } india)
        {
            india.PayRunChanged -= OnPayRunChanged;
        }

        if (App.IndiaRemittanceModalViewModel is { } indiaPayments)
        {
            indiaPayments.Recorded -= OnPayRunChanged;
        }

        if (App.IndiaFinalSettlementModalViewModel is { } settlement)
        {
            settlement.SettlementChanged -= OnPayRunChanged;
        }

        if (App.IndiaBonusGratuityModalViewModel is { } bonus)
        {
            bonus.PayRunChanged -= OnPayRunChanged;
        }

        if (App.ZaPayrollHub is { } za)
        {
            za.Changed -= OnPayRunChanged;
        }

        if (App.SgPayrollHub is { } sg)
        {
            sg.Changed -= OnPayRunChanged;
        }

        if (App.IePayrollHub is { } ie)
        {
            ie.Changed -= OnPayRunChanged;
        }

        if (App.CoPayrollHub is { } co)
        {
            co.Changed -= OnPayRunChanged;
        }

        App.PlanStatusChanged -= OnPlanStatusChanged;
    }

    private void OnPlanStatusChanged(object? sender, PlanStatusChangedEventArgs e)
    {
        PlanCoversCanadaOnly = e.CanadianPayrollOnly;
        HasPayroll = e.HasPayrollFeatures;
        OnPropertyChanged(nameof(PayrollUpgradeTitle));
    }

    private void OnPayRunChanged(object? sender, EventArgs e) => Load();

    #region Column visibility

    private static readonly ColumnVisibilityDefaults ColumnDefaults = new("PayRuns", new Dictionary<string, bool>
    {
        ["PayDate"] = true,
        ["Period"] = true,
        ["Employees"] = true,
        ["Gross"] = true,
        ["Net"] = true,
        ["Status"] = true,
    });

    protected override ColumnVisibilityDefaults ColumnVisibility => ColumnDefaults;

    [ObservableProperty]
    private bool _showPayDateColumn = ColumnDefaults.Load("PayDate");

    [ObservableProperty]
    private bool _showPeriodColumn = ColumnDefaults.Load("Period");

    [ObservableProperty]
    private bool _showEmployeesColumn = ColumnDefaults.Load("Employees");

    [ObservableProperty]
    private bool _showGrossColumn = ColumnDefaults.Load("Gross");

    [ObservableProperty]
    private bool _showNetColumn = ColumnDefaults.Load("Net");

    [ObservableProperty]
    private bool _showStatusColumn = ColumnDefaults.Load("Status");

    #endregion

    #region Country text

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnitedStates))]
    [NotifyPropertyChangedFor(nameof(IsIndia))]
    [NotifyPropertyChangedFor(nameof(IsCanada))]
    [NotifyPropertyChangedFor(nameof(IsSouthAfrica))]
    [NotifyPropertyChangedFor(nameof(IsSingapore))]
    [NotifyPropertyChangedFor(nameof(IsIreland))]
    [NotifyPropertyChangedFor(nameof(IsColombia))]
    private PayrollRegion _region;

    public bool IsUnitedStates => Region == PayrollRegion.UnitedStates;

    public bool IsIndia => Region == PayrollRegion.India;

    public bool IsCanada => Region == PayrollRegion.Canada;

    public bool IsSouthAfrica => Region == PayrollRegion.SouthAfrica;

    public bool IsSingapore => Region == PayrollRegion.Singapore;

    [ObservableProperty]
    private string _recordRemittanceTip = "Record what you paid CRA, so it is no longer shown as owed".Translate();

    [ObservableProperty]
    private string _recordRemittanceText = "Record remittance".Translate();

    [ObservableProperty]
    private string _remittanceYearLabel = "Remittance this year".Translate();

    [ObservableProperty]
    private string _unlockTitle = "Unlock Canadian Payroll".Translate();

    [ObservableProperty]
    private string _yearEndTip = "T4 slips and the file CRA needs".Translate();

    [ObservableProperty]
    private string _emptyMessage = CanadianEmptyMessage;

    private static string CanadianEmptyMessage =>
        "Run payroll to work out deductions, produce pay stubs and record the wages. Payroll is Canada only: it uses CRA rates for every province and territory.".Translate();

    private static string UsEmptyMessage =>
        "Run payroll for any US state to work out federal, state and local taxes, produce pay stubs and record the wages.".Translate();

    private static string IndiaEmptyMessage =>
        "Run payroll to work out PF, ESI, Professional Tax and income tax, produce payslips and record the wages.".Translate();

    private void RefreshCountryText()
    {
        Region = PayrollCountry.For();
        RecordRemittanceTip = IsCanada
            ? "Record what you paid CRA, so it is no longer shown as owed".Translate()
            : "Record what you paid each agency, so it is no longer shown as owed".Translate();
        RecordRemittanceText = IsCanada ? "Record remittance".Translate() : "Record payments".Translate();
        RemittanceYearLabel = Region switch
        {
            PayrollRegion.UnitedStates => "Payroll taxes this year".Translate(),
            PayrollRegion.India => "Owed to government".Translate(),
            _ => "Remittance this year".Translate(),
        };
        UnlockTitle = IsCanada ? "Unlock Canadian Payroll".Translate() : "Unlock Payroll".Translate();
        YearEndTip = Region switch
        {
            PayrollRegion.UnitedStates => "W-2s and the quarterly and annual payroll returns".Translate(),
            PayrollRegion.India => "The PF, ESI and TDS files and the yearly statements".Translate(),
            _ => "T4 slips and the file CRA needs".Translate(),
        };
        EmptyMessage = Region switch
        {
            PayrollRegion.UnitedStates => UsEmptyMessage,
            PayrollRegion.India => IndiaEmptyMessage,
            _ => CanadianEmptyMessage,
        };

        switch (Region)
        {
            case PayrollRegion.SouthAfrica:
                ApplyZaText();
                break;
            case PayrollRegion.Singapore:
                ApplySgText();
                break;
            case PayrollRegion.Ireland:
                ApplyIeText();
                break;
            case PayrollRegion.Colombia:
                ApplyCoText();
                break;
        }
    }

    protected override void OnLanguageChanged(object? sender, LanguageChangedEventArgs e)
    {
        RefreshCountryText();
        OnPropertyChanged(nameof(PayrollUpgradeTitle));
        base.OnLanguageChanged(sender, e);
    }

    #endregion

    #region Commands

    /// <summary>The rate editions the setup check reads; tests swap in their own.</summary>
    public UsPayrollRateService Rates { get; set; } = UsPayrollRateService.Shared;

    // The rate service whose first read the page is waiting on, so a second Load doesn't start a second wait.
    private UsPayrollRateService? _awaitedRates;

    /// <summary>The wait for the first read of the US rates, which ends once the due figures are filled in.</summary>
    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    private void OpenPayrollSetup()
    {
        switch (PayrollCountry.For(App.CompanyManager?.CompanyData))
        {
            case PayrollRegion.India:
                IndiaPayrollWindows.OpenSetup();
                return;
            case PayrollRegion.SouthAfrica:
                ZaPayrollWindows.OpenSetup();
                return;
            case PayrollRegion.Singapore:
                SgPayrollWindows.OpenSetup();
                return;
            case PayrollRegion.Ireland:
                IeOpen(IePayrollWindows.OpenSetup);
                return;
            case PayrollRegion.Colombia:
                CoOpen(CoPayrollWindows.OpenSetup);
                return;
        }

        App.UsPayrollSetupModalViewModel?.Open();
    }

    /// <summary>Year end is a modal rather than a nav item because it is used once a year, and it needs no plan because its slips come from pay runs already recorded.</summary>
    [RelayCommand]
    private void OpenYearEnd()
    {
        switch (PayrollCountry.For(App.CompanyManager?.CompanyData))
        {
            case PayrollRegion.UnitedStates:
                App.UsYearEndModalViewModel?.Open();
                return;
            case PayrollRegion.India:
                IndiaPayrollWindows.OpenFilings();
                return;
            case PayrollRegion.SouthAfrica:
                ZaPayrollWindows.OpenFilings();
                return;
            case PayrollRegion.Singapore:
                SgPayrollWindows.OpenFilings();
                return;
            case PayrollRegion.Ireland:
                IeOpen(IePayrollWindows.OpenSubmissions);
                return;
            case PayrollRegion.Colombia:
                CoOpen(CoPayrollWindows.OpenNomina);
                return;
            default:
                App.YearEndModalViewModel?.Open();
                return;
        }
    }

    /// <summary>The window for an India company's statutory bonus and gratuity, where only paying them needs the payroll plan.</summary>
    [RelayCommand]
    private void OpenBonusAndGratuity() => IndiaPayrollWindows.OpenBonusAndGratuity();

    [RelayCommand]
    private void OpenDueDates() => App.DueDatesModalViewModel?.Open(DueDateKind.Payroll);

    /// <summary>
    /// Records paying the remittance owed for every pay run paid by today, as one expense per agency, so the
    /// Balance Sheet stops showing it as owed and the cash leaves the books on the day it was paid.
    /// </summary>
    [RelayCommand]
    private async Task RecordRemittanceAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null)
            return;

        switch (PayrollCountry.For(data))
        {
            case PayrollRegion.UnitedStates:
                App.UsRemittanceModalViewModel?.Open();
                return;
            case PayrollRegion.India:
                IndiaPayrollWindows.OpenRecordPayments();
                return;
            case PayrollRegion.SouthAfrica:
                ZaPayrollWindows.OpenRecordPayments();
                return;
            case PayrollRegion.Singapore:
                SgPayrollWindows.OpenRecordPayments();
                return;
            case PayrollRegion.Ireland:
                IeOpen(IePayrollWindows.OpenRecordPayments);
                return;
            case PayrollRegion.Colombia:
                CoOpen(CoPayrollWindows.OpenPila);
                return;
        }

        var today = DateTime.Today;
        var cra = PayrollBooks.Owed(data, PayrollBooks.Agency.Cra, today);
        var quebec = PayrollBooks.Owed(data, PayrollBooks.Agency.Quebec, today);
        if (cra == 0 && quebec == 0)
            return;

        if (App.ConfirmationDialog is { } confirm)
        {
            var amounts = quebec == 0
                ? "{0} to CRA".TranslateFormat(CurrencyService.Format(cra))
                : cra == 0
                    ? "{0} to Revenu Quebec".TranslateFormat(CurrencyService.Format(quebec))
                    : "{0} to CRA and {1} to Revenu Quebec".TranslateFormat(CurrencyService.Format(cra), CurrencyService.Format(quebec));
            var result = await confirm.ShowAsync(new ConfirmationDialogOptions
            {
                Title = "Record remittance paid?".Translate(),
                Message = ("This records {0} as paid today, as an expense, and takes it off what the Balance Sheet " +
                           "shows as owed. Record it on the day the payment leaves your bank.").TranslateFormat(amounts),
                PrimaryButtonText = "Record payment".Translate(),
                CancelButtonText = "Cancel".Translate(),
            });
            if (result != ConfirmationResult.Primary)
                return;
        }

        var recorded = PayrollBooks.RecordRemittance(data, today);
        if (recorded.Count == 0)
            return;

        App.CompanyManager?.MarkAsChanged();
        HistoryFields.Note(recorded.ToDictionary(
            r => r.Agency == PayrollBooks.Agency.Cra ? "Paid to CRA" : "Paid to Revenu Quebec",
            r => new Core.Models.FieldChange { NewValue = $"{HistoryFields.Money(r.Expense.Total, r.Expense.OriginalCurrency)}, pay runs {string.Join(", ", r.Runs.Select(run => run.Id))}" }));
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Record payroll remittance",
            () =>
            {
                PayrollBooks.UndoRemittance(data, recorded);
                App.CompanyManager?.MarkAsChanged();
                Load();
            },
            () =>
            {
                PayrollBooks.RedoRemittance(data, recorded);
                App.CompanyManager?.MarkAsChanged();
                Load();
            }));

        Load();
    }

    [RelayCommand]
    private async Task RunPayrollAsync()
    {
        if (!HasPayroll)
        {
            UpgradeRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        switch (PayrollCountry.For(App.CompanyManager?.CompanyData))
        {
            case PayrollRegion.India:
                IndiaPayrollWindows.OpenRunPayroll();
                return;
            case PayrollRegion.SouthAfrica:
                ZaPayrollWindows.OpenRunPayroll();
                return;
            case PayrollRegion.Singapore:
                SgPayrollWindows.OpenRunPayroll();
                return;
            case PayrollRegion.Ireland:
                IePayrollWindows.OpenRunPayroll();
                return;
            case PayrollRegion.Colombia:
                CoPayrollWindows.OpenRunPayroll();
                return;
        }

        if (App.CompanyManager?.CompanyData is not { } data || !PayrollCountry.IsUnitedStates(data))
        {
            App.PayRunModalsViewModel?.OpenRunModal();
            return;
        }

        if (!Rates.IsLoaded)
        {
            // The run window says the tables are loading, so the button answers at once and the setup check follows the read.
            App.PayRunModalsViewModel?.OpenRunModal();
            try
            {
                await Rates.LoadAsync();
            }
            catch (Exception ex)
            {
                App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadUsRates");
                return;
            }

            if (App.PayRunModalsViewModel is { IsRunModalOpen: true } modals && UsPayrollSetupCheck.Missing(data, Rates).Count > 0)
            {
                modals.CloseRunModalCommand.Execute(null);
                App.UsPayrollSetupModalViewModel?.Open(thenRunPayroll: true);
            }

            return;
        }

        // The setup window lists what is missing, so a US company is sent there until it is filled in.
        if (UsPayrollSetupCheck.Missing(data, Rates).Count > 0)
        {
            App.UsPayrollSetupModalViewModel?.Open(thenRunPayroll: true);
            return;
        }

        App.PayRunModalsViewModel?.OpenRunModal();
    }

    /// <summary>
    /// Opens the run's stubs in the viewer, one employee at a time, picked by name.
    ///
    /// Each stub is composed only when it is selected.
    ///
    /// Still separate from downloading. This is for checking a figure on screen; the download
    /// writes one file per person, because that is what gets handed over and nobody should
    /// receive a PDF containing a colleague's pay.
    /// </summary>
    [RelayCommand]
    private void ViewStubs(PayRunDisplayItem? item)
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        PayRun? run = _all.FirstOrDefault(r => r.Id == item?.Id);

        if (data == null || run == null || run.Lines.Count == 0)
        {
            return;
        }

        try
        {
            string symbol = CurrencyService.CurrentSymbol;
            bool isUs = run.RateEditionId.StartsWith("US-", StringComparison.Ordinal);
            bool isIndia = run.RateEditionId.StartsWith("IN-", StringComparison.Ordinal);
            bool isSouthAfrica = run.RateEditionId.StartsWith("ZA-", StringComparison.Ordinal);
            bool isSingapore = run.RateEditionId.StartsWith("SG-", StringComparison.Ordinal);
            bool isIreland = run.RateEditionId.StartsWith("IE-", StringComparison.Ordinal);
            bool isColombia = CoPayrollService.IsColombian(run);

            // One entry per employee, each holding a closure rather than bytes. Nothing is rendered until a name is chosen, and the viewer's cache keeps a second look at the same person instant.
            var documents = run.Lines.Select(line => new ViewerDocument
            {
                Name = line.EmployeeName,
                FileName = $"{run.PayDate:yyyy-MM-dd}-{SafeFileName.Create(line.EmployeeName, "export", replaceSpaces: true)}.pdf",

                // Year to date up to but not including this run, so the stub's own figures are
                // what gets added to it rather than counted twice. Same rule as the download.
                LoadAsync = () => Task.Run(() =>
                {
                    if (isUs)
                    {
                        return UsPayStubPdfRenderer.Render(data, run, line, symbol, LanguageServiceTranslationProvider.Instance);
                    }

                    if (isIndia)
                    {
                        return IndiaSettlementPdfRenderer.RenderFor(data, run, line, LanguageServiceTranslationProvider.Instance);
                    }

                    if (isSouthAfrica)
                    {
                        return ZaPayrollWindows.PayslipPdf(data, run, line);
                    }

                    if (isSingapore)
                    {
                        return SgPayrollWindows.PayslipPdf(data, run, line);
                    }

                    if (isIreland)
                    {
                        return IePayrollWindows.PayslipPdf(data, run, line);
                    }

                    if (isColombia)
                    {
                        return CoPayslipPdfRenderer.Render(data, run, line);
                    }

                    PayrollYearToDate ytd = _payroll.YearToDateFor(data, line.EmployeeId, run);
                    return PayStubPdfRenderer.Render(run, line, ytd, data, symbol);
                }),
            }).ToList();

            App.ReceiptViewerModal?.ShowDocumentSet(
                "Pay stubs: {0}".TranslateFormat(run.PayDate.ToString("d MMMM yyyy")),
                documents);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.ViewStubs");
        }
    }

    /// <summary>
    /// Saves a pay stub PDF for every employee on the run. One file each, since a stub is
    /// handed to one person and nobody should see anyone else's pay.
    /// </summary>
    [RelayCommand]
    private async Task DownloadStubsAsync(PayRunDisplayItem? item)
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        PayRun? run = _all.FirstOrDefault(r => r.Id == item?.Id);

        if (data == null || run == null || run.Lines.Count == 0)
        {
            return;
        }

        var topLevel = App.DesktopMainWindow;

        if (topLevel?.StorageProvider == null)
        {
            return;
        }

        try
        {
            IReadOnlyList<IStorageFolder> folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions
                {
                    Title = "Choose where to save the pay stubs".Translate(),
                    AllowMultiple = false,
                });

            if (folders.Count == 0)
            {
                return;
            }

            // One stub each, so anything but a single-employee run gets its own folder
            // rather than scattering PDFs through whatever the user picked.
            string directory = ExportFolderHelper.Resolve(
                folders[0].Path.LocalPath,
                $"Pay stubs {run.PayDate:yyyy-MM-dd}",
                run.Lines.Count);

            string symbol = CurrencyService.CurrentSymbol;

            foreach (PayRunLine line in run.Lines)
            {
                byte[] bytes;

                if (run.RateEditionId.StartsWith("US-", StringComparison.Ordinal))
                {
                    bytes = await Task.Run(() => UsPayStubPdfRenderer.Render(data, run, line, symbol, LanguageServiceTranslationProvider.Instance));
                }
                else if (run.RateEditionId.StartsWith("IN-", StringComparison.Ordinal))
                {
                    bytes = await Task.Run(() => IndiaSettlementPdfRenderer.RenderFor(data, run, line, LanguageServiceTranslationProvider.Instance));
                }
                else if (run.RateEditionId.StartsWith("ZA-", StringComparison.Ordinal))
                {
                    bytes = await Task.Run(() => ZaPayrollWindows.PayslipPdf(data, run, line));
                }
                else if (run.RateEditionId.StartsWith("SG-", StringComparison.Ordinal))
                {
                    bytes = await Task.Run(() => SgPayrollWindows.PayslipPdf(data, run, line));
                }
                else if (run.RateEditionId.StartsWith("IE-", StringComparison.Ordinal))
                {
                    bytes = await Task.Run(() => IePayrollWindows.PayslipPdf(data, run, line));
                }
                else if (CoPayrollService.IsColombian(run))
                {
                    bytes = await Task.Run(() => CoPayslipPdfRenderer.Render(data, run, line));
                }
                else
                {
                    // Year to date up to but not including this run, so the stub's own figures
                    // are what gets added to it rather than counted twice.
                    PayrollYearToDate ytd = _payroll.YearToDateFor(data, line.EmployeeId, run);

                    bytes = await Task.Run(() => PayStubPdfRenderer.Render(run, line, ytd, data, symbol));
                }


                string name = $"{run.PayDate:yyyy-MM-dd}-{SafeFileName.Create(line.EmployeeName, "export", replaceSpaces: true)}.pdf";

                await File.WriteAllBytesAsync(UnusedPath.ForFile(Path.Combine(directory, name)), bytes);
            }

            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayStubsExported);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Payroll.DownloadStubs");
        }
    }

    /// <summary>
    /// Cancels an approved run by writing a reversing one. Nothing is deleted, because a stub
    /// may already be in someone's hands.
    /// </summary>
    [RelayCommand]
    private async Task VoidRunAsync(PayRunDisplayItem? item)
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        PayRun? run = _all.FirstOrDefault(r => r.Id == item?.Id);

        if (data == null || run == null || run.Status != PayRunStatus.Approved)
        {
            return;
        }

        bool isIreland = PayrollCountry.For(data) == PayrollRegion.Ireland;
        if (isIreland && !HasPayroll)
        {
            UpgradeRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (App.ConfirmationDialog is { } confirm)
        {
            string message = ("Pay run {0} will be reversed and the wage expenses it created will be " +
                              "removed. The run stays in the list so the history survives.").TranslateFormat(run.Id);
            if (isIreland && IeSentToRevenue(data, run))
            {
                message += "\n\n" + "Revenue asks you to amend rather than delete. Void only if the money never went out.".Translate();
            }

            foreach ((string name, decimal amount) in CollectedLaterFor(data, run))
            {
                message += "\n\n" + ("A later pay run took back {1} of tax on tips from {0} that this run could not collect. " +
                                     "After voiding, that much was withheld too much; refund it to them.")
                    .TranslateFormat(name, CurrencyService.Format(amount));
            }

            ConfirmationResult result = await confirm.ShowAsync(new ConfirmationDialogOptions
            {
                Title = "Void this pay run?".Translate(),
                Message = message,
                PrimaryButtonText = "Void".Translate(),
                CancelButtonText = "Cancel".Translate(),
                IsPrimaryDestructive = true,
            });

            if (result != ConfirmationResult.Primary)
            {
                return;
            }
        }

        // Snapshot what void is about to remove, so undo can put it back.
        List<Core.Models.Transactions.Expense> removed = run.Lines
            .Where(l => l.ExpenseId is { Length: > 0 })
            .Select(l => data.Expenses.FirstOrDefault(e => e.Id == l.ExpenseId))
            .Where(e => e != null)
            .Select(e => e!)
            .ToList();

        List<(PayRunLine Line, string? ExpenseId)> expenseIds =
            run.Lines.Select(l => (l, l.ExpenseId)).ToList();
        Action leavingBefore = ZaLeavingAsNow(data, run);

        PayRun? reversal = PayrollCountry.For(data) switch
        {
            PayrollRegion.UnitedStates => new UsPayrollService().Void(data, run),
            PayrollRegion.India => new IndiaPayrollService().Void(data, run),
            PayrollRegion.SouthAfrica => ZaPayrollWindows.VoidRun(data, run),
            PayrollRegion.Singapore => SgPayrollWindows.VoidRun(data, run),
            PayrollRegion.Ireland => IePayrollWindows.VoidRun(data, run),
            _ => _payroll.Void(data, run),
        };
        if (reversal == null)
        {
            return;
        }

        App.CompanyManager?.MarkAsChanged();
        Action leavingAfter = ZaLeavingAsNow(data, run);

        HistoryFields.Note(new()
        {
            ["Status"] = new() { OldValue = HistoryFields.Words(PayRunStatus.Approved), NewValue = HistoryFields.Words(run.Status) }
        });
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Void pay run {run.Id}",
            () =>
            {
                data.PayRuns.RemoveRecord(reversal);
                PayrollService.RestoreWageExpenses(data, removed);
                run.Status = PayRunStatus.Approved;
                foreach ((PayRunLine line, string? expenseId) in expenseIds)
                {
                    line.ExpenseId = expenseId;
                }

                leavingBefore();

                App.CompanyManager?.MarkAsChanged();
                Load();
            },
            () =>
            {
                data.PayRuns.RestoreRecord(reversal);
                PayrollService.RemoveWageExpenses(data, removed);
                run.Status = PayRunStatus.Void;
                foreach ((PayRunLine line, string? _) in expenseIds)
                {
                    line.ExpenseId = null;
                }

                leavingAfter();

                App.CompanyManager?.MarkAsChanged();
                Load();
            }));

        Load();
    }

    // Voiding does not give back what a later run took for this run's shortfalls, so the owner is told whose and how much to refund.
    private static List<(string Name, decimal Amount)> CollectedLaterFor(CompanyData data, PayRun run)
    {
        var counted = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 } && r.PayDate.Year == run.PayDate.Year)
            .ToList();
        var collected = new List<(string Name, decimal Amount)>();

        foreach (IGrouping<string, PayRunLine> employee in run.Lines.Where(l => l.Us != null).GroupBy(l => l.EmployeeId))
        {
            var parts = UsTips.Parts(counted
                .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Key && l.Us != null)
                    .SelectMany(l => l.Us!.Taxes.Select(t => (r.PayDate, t)))));
            decimal amount = employee.SelectMany(l => l.Us!.Taxes).GroupBy(t => t.Code).Sum(code => Math.Min(code.Sum(t => t.TipShortfall),
                parts.Where(p => p.Outcome == UsTipOutcome.Collected && p.Code == code.Key && p.PaidOn == run.PayDate.Date).Sum(p => p.Amount)));
            if (amount > 0m)
            {
                collected.Add((employee.First().EmployeeName, amount));
            }
        }

        return collected;
    }

    #endregion

    protected override void OnSortOrPageChanged() => Filter();

    public void Load()
    {
        _all.Clear();
        RefreshCountryText();
        if (IsUnitedStates)
        {
            UsPayrollRateUpdateService.CheckForUpdateOnce();
        }
        else if (IsIndia)
        {
            IndiaPayrollRateUpdateService.CheckForUpdateOnce();
        }
        else if (IsSouthAfrica)
        {
            ZaPayrollWindows.CheckForRateUpdate();
        }
        else if (IsSingapore)
        {
            SgPayrollWindows.CheckForRateUpdate();
        }
        else if (IsIreland)
        {
            IePayrollWindows.CheckForRateUpdate();
        }

        List<PayRun>? runs = App.CompanyManager?.CompanyData?.PayRuns;
        if (runs != null)
        {
            _all.AddRange(runs);
        }

        // Both prompts key off whether anything real is here, so they have to be re-read after
        // the list is rebuilt and not only when the plan changes.
        OnPropertyChanged(nameof(ShowTeaser));
        OnPropertyChanged(nameof(ShowPayrollUpgradePrompt));

        if (ShowTeaser)
        {
            PopulateSampleData();
            return;
        }

        UpdateStatistics();
        Filter();
    }

    /// <summary>
    /// Fills the page with figures for the upgrade teaser to sit over, so a free user sees the
    /// shape of a payroll rather than an empty table.
    ///
    /// Deliberately unmistakable: every row is marked Sample and every amount is a round number.
    /// These are wages, and a plausible-looking figure someone might read as their own is a
    /// worse outcome than a less convincing teaser. Nothing here is written anywhere; the rows
    /// go straight into the display collection and never into <see cref="_all"/>, so no command
    /// can find a run behind them.
    /// </summary>
    private void PopulateSampleData()
    {
        switch (Region)
        {
            case PayrollRegion.India:
                PopulateIndiaSampleData();
                return;
            case PayrollRegion.SouthAfrica:
                PopulateZaSampleData();
                return;
            case PayrollRegion.Singapore:
                PopulateSgSampleData();
                return;
            case PayrollRegion.Ireland:
                PopulateIeSampleData();
                return;
            case PayrollRegion.Colombia:
                PopulateCoSampleData();
                return;
        }

        ApprovedCount = 3;
        YearToDateGross = CurrencyService.Format(54000m);
        YearToDateRemittance = CurrencyService.Format(14850m);
        RemittanceDue = CurrencyService.Format(4950m);
        RemittanceDueLabel = "Due to CRA";
        RemittanceDueQuebec = null;

        // Semi-monthly, all in the past, so nothing reads as a deadline the owner has missed.
        var firstOfMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        DateTime lastMonth = firstOfMonth.AddMonths(-1);
        DateTime monthBefore = firstOfMonth.AddMonths(-2);

        PayRuns.Clear();

        PayRuns.Add(SampleRun(firstOfMonth.AddDays(-1), lastMonth.AddDays(15), firstOfMonth.AddDays(-1), 9000m, 6480m));
        PayRuns.Add(SampleRun(lastMonth.AddDays(14), lastMonth, lastMonth.AddDays(14), 9000m, 6480m));
        PayRuns.Add(SampleRun(lastMonth.AddDays(-1), monthBefore.AddDays(15), lastMonth.AddDays(-1), 8500m, 6140m));

        TotalPages = 1;
        CurrentPage = 1;
        PaginationText = PaginationTextHelper.FormatPaginationText(
            PayRuns.Count, 1, PageSize, 1, "pay run", "pay runs");

        NotifyPaginationChanged();
    }

    /// <summary>The teaser's figures for a company in India: three monthly runs in round rupees, marked Sample like the rest.</summary>
    private void PopulateIndiaSampleData()
    {
        ApprovedCount = 3;
        YearToDateGross = IndiaPayText.Rupees(7_50_000m);
        YearToDateRemittance = IndiaPayText.Rupees(38_000m);
        OwedToGovernmentFor = "PF, ESI, PT".Translate();
        RemittanceDue = IndiaPayText.Rupees(29_000m);
        RemittanceDueLabel = "Due next".Translate();
        RemittanceDueQuebec = null;
        var firstOfMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        DueNextFor = "{0} by {1}".TranslateFormat("PF and ESI".Translate(), IndiaPayText.Date(firstOfMonth.AddDays(14)));

        PayRuns.Clear();
        for (int back = 1; back <= 3; back++)
        {
            DateTime month = firstOfMonth.AddMonths(-back);
            DateTime end = month.AddMonths(1).AddDays(-1);
            PayRuns.Add(new PayRunDisplayItem
            {
                Id = string.Empty,
                PayDate = IndiaPayText.Date(end),
                Period = IndiaPeriod(month, end),
                Employees = "6",
                Gross = IndiaPayText.Amount(2_50_000m),
                Net = IndiaPayText.Amount(2_28_000m),
                Status = "Sample",
                IsApproved = false,
            });
        }

        TotalPages = 1;
        CurrentPage = 1;
        PaginationText = PaginationTextHelper.FormatPaginationText(PayRuns.Count, 1, PageSize, 1, "pay run", "pay runs");
        NotifyPaginationChanged();
    }

    /// <summary>A period as the India page shows it: "1–31 Dec 2026" inside one month, otherwise both dates.</summary>
    internal static string IndiaPeriod(DateTime start, DateTime end) =>
        start.Year == end.Year && start.Month == end.Month
            ? $"{start.Day}–{end.Day} {end.ToString("MMM yyyy", CultureInfo.InvariantCulture)}"
            : $"{IndiaPayText.Date(start)} – {IndiaPayText.Date(end)}";

    private static PayRunDisplayItem SampleRun(
        DateTime payDate, DateTime periodStart, DateTime periodEnd, decimal gross, decimal net) => new()
    {
        Id = string.Empty,
        PayDate = payDate.ToString("yyyy-MM-dd"),
        Period = $"{periodStart:yyyy-MM-dd} to {periodEnd:yyyy-MM-dd}",
        Employees = "3",
        Gross = CurrencyService.Format(gross),
        Net = CurrencyService.Format(net),
        Status = "Sample",

        // Nothing to view, download or void, and the teaser blocks hit-testing anyway.
        IsApproved = false,
    };

    private void UpdateStatistics()
    {
        if (App.CompanyManager?.CompanyData is { } countryData)
        {
            switch (PayrollCountry.For(countryData))
            {
                case PayrollRegion.India:
                    UpdateIndiaStatistics(countryData);
                    return;
                case PayrollRegion.SouthAfrica:
                    UpdateZaStatistics(countryData);
                    return;
                case PayrollRegion.Singapore:
                    UpdateSgStatistics(countryData);
                    return;
                case PayrollRegion.Ireland:
                    UpdateIeStatistics(countryData);
                    return;
                case PayrollRegion.Colombia:
                    UpdateCoStatistics(countryData);
                    return;
            }
        }

        int year = DateTime.Today.Year;

        // Money totals include voided runs, because their reversals are included too and the pair cancels to zero.
        List<PayRun> thisYear = _all
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Year == year)
            .ToList();

        ApprovedCount = thisYear.Count(r => r.Status == PayRunStatus.Approved
                                            && r.VoidsPayRunId is not { Length: > 0 });
        YearToDateGross = CurrencyService.Format(thisYear.Sum(r => r.TotalGross));
        YearToDateRemittance = CurrencyService.Format(thisYear.Sum(r => r.TotalRemittance));

        if (App.CompanyManager?.CompanyData is { } usData && PayrollCountry.IsUnitedStates(usData))
        {
            RemittanceDueLabel = "Due next".Translate();
            RemittanceScheduleHint = "Set the IRS and state deposit schedules under Payroll setup.".Translate();
            if (!Rates.IsLoaded)
            {
                // The first read checks cached rate files, which can take a second, so the due figures follow it rather than hold up the page.
                HasRemittanceOwing = false;
                RemittanceDue = string.Empty;
                RemittanceDueQuebec = "Loading the US payroll tables...".Translate();
                if (_awaitedRates != Rates)
                {
                    _awaitedRates = Rates;
                    RatesLoaded = UpdateWhenRatesLoadAsync(Rates);
                }

                return;
            }

            var owed = UsRemittances.Owed(usData, DateTime.Today, Rates);
            HasRemittanceOwing = owed.Count > 0;
            RemittanceDue = CurrencyService.Format(UsRemittanceModalViewModel.NextDueAmount(owed));
            RemittanceDueQuebec = UsRemittanceModalViewModel.NextDueText(owed);
            return;
        }

        // Read off every run rather than off thisYear, because the deadline in the first half of
        // January covers the previous December.
        RemitterType remitter = App.CompanyManager?.CompanyData?.Settings.Company.RemitterType
                                ?? RemitterType.Regular;

        (decimal due, decimal quebec, DateTime dueDate) =
            PayrollService.NextRemittanceByAgency(_all, DateTime.Today, remitter, App.CompanyManager?.CompanyData?.Expenses);

        // A voided run and its reversal cancel out, so it is what they add up to that says whether anything is owed.
        HasRemittanceOwing = App.CompanyManager?.CompanyData is { } data
                             && (PayrollBooks.Owed(data, PayrollBooks.Agency.Cra, DateTime.Today) > 0
                                 || PayrollBooks.Owed(data, PayrollBooks.Agency.Quebec, DateTime.Today) > 0);

        RemittanceDue = CurrencyService.Format(due);
        RemittanceDueLabel = $"Due to CRA by {dueDate:d MMMM}";
        RemittanceDueQuebec = quebec > 0 ? $"Plus {CurrencyService.Format(quebec)} to Revenu Quebec" : null;
        RemittanceScheduleHint =
            $"{remitter.DisplayName()}. {remitter.Description()} Change it under Year end if CRA "
            + "has you on a different schedule.";
    }

    /// <summary>The India rate editions the due dates are read from; tests swap in their own.</summary>
    public IndiaPayrollRateService IndiaRates { get; set; } = IndiaPayrollRateService.Shared;

    /// <summary>The day the India cards are counted on, today unless a test picks another.</summary>
    public DateTime? IndiaAsOf { get; set; }

    // The India rate service whose first read the page is waiting on, so a second Load doesn't start a second wait.
    private IndiaPayrollRateService? _awaitedIndiaRates;

    /// <summary>The wait for the first read of the India rates, which ends once the due figures are filled in.</summary>
    internal Task IndiaRatesLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>The cards for a company in India, whose payroll year starts in April and whose dues go to several bodies at once.</summary>
    private void UpdateIndiaStatistics(CompanyData data)
    {
        DateTime today = (IndiaAsOf ?? DateTime.Today).Date;
        DateTime taxYear = IndiaTaxYear.Start(today);

        // Money totals include voided runs, because their reversals are included too and the pair cancels to zero.
        List<PayRun> thisYear = _all
            .Where(r => r.Status != PayRunStatus.Draft && IndiaTaxYear.Start(r.PayDate) == taxYear)
            .ToList();

        ApprovedCount = thisYear.Count(r => r.Status == PayRunStatus.Approved
                                            && r.VoidsPayRunId is not { Length: > 0 });
        YearToDateGross = IndiaPayText.Rupees(thisYear.Sum(r => r.TotalGross));

        decimal owed = PayrollBooks.OwingAsOf(data, today).Sum(o => o.Amount);
        YearToDateRemittance = IndiaPayText.Rupees(owed);
        HasRemittanceOwing = owed > 0;
        RemittanceDueLabel = "Due next".Translate();
        RemittanceDueQuebec = null;
        RemittanceScheduleHint = string.Empty;

        if (!IndiaRates.IsLoaded && _awaitedIndiaRates != IndiaRates)
        {
            _awaitedIndiaRates = IndiaRates;
            IndiaRatesLoaded = UpdateWhenIndiaRatesLoadAsync(IndiaRates);
        }

        // A void and its reversal are owed on the same day to the same body, so adding them up cancels both.
        List<IndiaRunDue> unpaid = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date <= today && r.Lines.Any(l => l.India != null))
            .SelectMany(r => IndiaPayrollDues.For(data, r, IndiaRates.IsLoaded ? IndiaRates.GetForDate(r.PayDate) : null)
                .Where(d => !IndiaPaid(data, r, d.AgencyId, today)))
            .GroupBy(d => (d.AgencyId, d.Due))
            .Select(g => g.First() with { Amount = g.Sum(d => d.Amount) })
            .Where(d => d.Amount > 0m)
            .ToList();

        OwedToGovernmentFor = IndiaPayRunModalViewModel.OwedTo(unpaid.Select(d => d.Code));
        if (unpaid.Where(d => d.Due != null).Select(d => d.Due!.Value).DefaultIfEmpty().Min() is var next && next != default)
        {
            RemittanceDue = IndiaPayText.Rupees(unpaid.Where(d => d.Due == next).Sum(d => d.Amount));
            DueNextFor = IndiaPayRunModalViewModel.DueNextNote(unpaid, next);
        }
        else
        {
            RemittanceDue = IndiaPayText.Rupees(0m);
            DueNextFor = string.Empty;
        }
    }

    private static bool IndiaPaid(CompanyData data, PayRun run, string agencyId, DateTime date) =>
        run.IndiaRemittanceExpenseIds?.GetValueOrDefault(agencyId) is { Length: > 0 } id
        && data.Expenses.FirstOrDefault(e => e.Id == id) is { } expense
        && expense.Date.Date <= date.Date;

    /// <summary>Fills in the India due dates once the first read of the rates finishes.</summary>
    private async Task UpdateWhenIndiaRatesLoadAsync(IndiaPayrollRateService rates)
    {
        try
        {
            await rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadIndiaRates");
        }

        if (_awaitedIndiaRates != rates)
        {
            return;
        }

        _awaitedIndiaRates = null;
        if (rates.IsLoaded && !ShowTeaser && App.CompanyManager?.CompanyData is { } data && PayrollCountry.IsIndia(data))
        {
            UpdateIndiaStatistics(data);
        }
    }

    /// <summary>Fills in the US due figures once the first read of the rates finishes.</summary>
    private async Task UpdateWhenRatesLoadAsync(UsPayrollRateService rates)
    {
        try
        {
            await rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadUsRates");
        }

        if (_awaitedRates != rates)
        {
            return;
        }

        _awaitedRates = null;
        if (rates.IsLoaded && !ShowTeaser)
        {
            UpdateStatistics();
        }
        else
        {
            RemittanceDueQuebec = null;
        }
    }

    private void Filter()
    {
        // The teaser owns the collection while it is up. Sorting or paging would otherwise clear
        // the sample rows and leave the upgrade card floating over an empty table.
        if (ShowTeaser)
        {
            return;
        }

        PayRuns.Clear();

        IEnumerable<PayRun> filtered = _all;

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            string q = SearchQuery.Trim();
            filtered = filtered.Where(r =>
                r.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Lines.Any(l => l.EmployeeName.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }

        // Newest first: the run someone wants is almost always the last one.
        List<PayRun> ordered = filtered
            .OrderByDescending(r => r.PayDate)
            .ThenByDescending(r => r.Id, StringComparer.Ordinal)
            .ToList();

        foreach (PayRun run in Paginate(ordered, "pay run", "pay runs"))
        {
            PayRuns.Add(PayRunDisplayItem.From(run, App.CompanyManager?.CompanyData));
        }
    }

}

/// <summary>One row of the pay runs table, already formatted for display.</summary>
public partial class PayRunDisplayItem : ObservableObject
{
    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private string _payDate = string.Empty;

    [ObservableProperty]
    private string _period = string.Empty;

    [ObservableProperty]
    private string _employees = string.Empty;

    [ObservableProperty]
    private string _gross = string.Empty;

    [ObservableProperty]
    private string _net = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    /// <summary>Only an approved run can be voided, and only it has stubs worth printing.</summary>
    [ObservableProperty]
    private bool _isApproved;

    /// <summary>Why a filed return keeps this run from being voided, or null when its pay date is not in one.</summary>
    public string? LockedTooltip { get; init; }

    public bool CanVoid => IsApproved && LockedTooltip == null;

    public string VoidTip => LockedTooltip ?? "Void".Translate();

    public static PayRunDisplayItem From(PayRun run, CompanyData? data) =>
        run.RateEditionId.StartsWith("IN-", StringComparison.Ordinal) ? FromIndia(run, data)
        : run.RateEditionId.StartsWith("ZA-", StringComparison.Ordinal) ? FromZa(run, data)
        : run.RateEditionId.StartsWith("SG-", StringComparison.Ordinal) ? FromSg(run, data)
        : run.RateEditionId.StartsWith("IE-", StringComparison.Ordinal) ? FromIe(run, data)
        : CoPayrollService.IsColombian(run) ? FromCo(run, data)
        : Standard(run, data);

    /// <summary>A run in the Canadian and US style, which any country without a style of its own also gets.</summary>
    private static PayRunDisplayItem Standard(PayRun run, CompanyData? data) => new()
    {
        Id = run.Id,
        PayDate = run.PayDate.ToString("yyyy-MM-dd"),
        Period = $"{run.PeriodStart:yyyy-MM-dd} to {run.PeriodEnd:yyyy-MM-dd}",
        Employees = run.Lines.Count.ToString(),
        Gross = CurrencyService.Format(run.TotalGross),
        // What was paid, as on the review step and the pay stub, so it matches the bank transfer.
        Net = CurrencyService.Format(run.TotalNetPay + run.TotalMileage),
        Status = run.Status switch
        {
            PayRunStatus.Draft => "Draft",
            PayRunStatus.Void => "Void",
            _ => run.VoidsPayRunId is { Length: > 0 } ? "Reversal" : "Approved",
        },
        IsApproved = run.Status == PayRunStatus.Approved && run.VoidsPayRunId is not { Length: > 0 },
        LockedTooltip = FiledPeriodText.Tooltip(data, run.PayDate),
    };

    /// <summary>An India run in the page's own style: dates as Indian documents print them, the period as a month, and rupee amounts under the rupee column headings.</summary>
    private static PayRunDisplayItem FromIndia(PayRun run, CompanyData? data) => new()
    {
        Id = run.Id,
        PayDate = IndiaPayText.Date(run.PayDate),
        Period = PayRunsPageViewModel.IndiaPeriod(run.PeriodStart, run.PeriodEnd),
        Employees = run.Lines.Count.ToString(CultureInfo.InvariantCulture),
        Gross = IndiaPayText.Amount(run.TotalGross),
        Net = IndiaPayText.Amount(run.TotalNetPay + run.TotalMileage),
        Status = run.Status switch
        {
            PayRunStatus.Draft => "Draft",
            PayRunStatus.Void => "Void",
            _ => run.VoidsPayRunId is { Length: > 0 } ? "Reversal" : "Paid",
        },
        IsApproved = run.Status == PayRunStatus.Approved && run.VoidsPayRunId is not { Length: > 0 },
        LockedTooltip = FiledPeriodText.Tooltip(data, run.PayDate)
                        ?? (data != null && IndiaFinalSettlement.GratuityPaidLater(data, run) is { } gratuity
                            ? "Void pay run {0} first: it pays the gratuity this settlement left for later.".TranslateFormat(gratuity.Id)
                            : null),
    };
}
