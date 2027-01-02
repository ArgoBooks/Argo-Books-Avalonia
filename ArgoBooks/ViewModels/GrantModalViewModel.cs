using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The grant window: the award, its budget against what was spent, and the payments and reports the funder expects.</summary>
public partial class GrantModalViewModel(NonprofitChanges changes) : ViewModelBase
{
    public const int DetailsTab = 0;
    public const int BudgetTab = 1;
    public const int PaymentsTab = 2;

    private Grant? _editing;
    private string _id = string.Empty;
    private string _snapshot = string.Empty;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>Raised when the report needs the signer from Nonprofit setup first.</summary>
    public event EventHandler? SetupRequested;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsTab), nameof(IsBudgetTab), nameof(IsPaymentsTab))]
    private int _selectedTab;

    public bool IsDetailsTab => SelectedTab == DetailsTab;

    public bool IsBudgetTab => SelectedTab == BudgetTab;

    public bool IsPaymentsTab => SelectedTab == PaymentsTab;

    #region Details

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _nameError = string.Empty;

    [ObservableProperty]
    private string _datesError = string.Empty;

    [ObservableProperty]
    private List<NamedOption> _funders = [];

    [ObservableProperty]
    private NamedOption? _funder;

    [ObservableProperty]
    private string _funderReference = string.Empty;

    [ObservableProperty]
    private List<NamedOption> _funds = [];

    [ObservableProperty]
    private NamedOption? _fund;

    [ObservableProperty]
    private string _amountText = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _startDate;

    [ObservableProperty]
    private DateTimeOffset? _endDate;

    public IReadOnlyList<string> Stages { get; } = ["Applied".Translate(), "Awarded".Translate(), "Declined".Translate(), "Closed".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApplied))]
    private int _stageIndex;

    public bool IsApplied => StageIndex == (int)GrantStage.Applied;

    [ObservableProperty]
    private DateTimeOffset? _decisionExpected;

    [ObservableProperty]
    private string _contact = string.Empty;

    [ObservableProperty]
    private string _purpose = string.Empty;

    #endregion

    #region Budget

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOtherPeriod))]
    private List<NamedOption> _periods = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOtherPeriod))]
    private NamedOption? _period;

    partial void OnPeriodChanged(NamedOption? value) => FillBudget();

    public bool IsOtherPeriod => Period is GrantPeriodOption { IsOther: true };

    [ObservableProperty]
    private DateTimeOffset? _otherFrom;

    [ObservableProperty]
    private DateTimeOffset? _otherTo;

    partial void OnOtherFromChanged(DateTimeOffset? value) => FillBudget();

    partial void OnOtherToChanged(DateTimeOffset? value) => FillBudget();

    [ObservableProperty]
    private List<GrantBudgetRow> _budgetRows = [];

    [ObservableProperty]
    private string _budgetTotal = string.Empty;

    [ObservableProperty]
    private string _inPeriodTotal = string.Empty;

    [ObservableProperty]
    private string _toDateTotal = string.Empty;

    [ObservableProperty]
    private string _leftTotal = string.Empty;

    [ObservableProperty]
    private string _usedTotal = string.Empty;

    [ObservableProperty]
    private string _receivedText = string.Empty;

    [ObservableProperty]
    private string _spentText = string.Empty;

    [ObservableProperty]
    private string _unspentText = string.Empty;

    [ObservableProperty]
    private string _budgetNote = string.Empty;

    [ObservableProperty]
    private bool _hasBudget;

    /// <summary>What the report for the chosen period says to the funder, such as why a line is over budget.</summary>
    [ObservableProperty]
    private string _reportNotes = string.Empty;

    partial void OnReportNotesChanged(string value)
    {
        if (_notesReport != null)
            _notesReport.Explanation = value;
    }

    [ObservableProperty]
    private bool _isReportPeriod;

    private GrantReportEdit? _notesReport;

    /// <summary>The expense categories a budget line can be set against.</summary>
    [ObservableProperty]
    private List<NamedOption> _categories = [];

    public ObservableCollection<GrantBudgetLineEdit> BudgetLines { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingBudget))]
    private bool _isEditingBudget;

    public bool IsShowingBudget => !IsEditingBudget;

    [ObservableProperty]
    private string _budgetError = string.Empty;

    [ObservableProperty]
    private string _budgetLinesTotal = string.Empty;

    #endregion

    #region Payments and reports

    [ObservableProperty]
    private List<GrantInstallmentRow> _installments = [];

    [ObservableProperty]
    private List<GrantReportRow> _reports = [];

    [ObservableProperty]
    private string _installmentsTotal = string.Empty;

    /// <summary>The revenue records tagged with this grant, which a payment can be marked as received by.</summary>
    [ObservableProperty]
    private List<NamedOption> _receipts = [];

    public ObservableCollection<GrantInstallmentEdit> PaymentLines { get; } = [];

    public ObservableCollection<GrantReportEdit> ReportLines { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingPayments))]
    private bool _isEditingPayments;

    public bool IsShowingPayments => !IsEditingPayments;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingReports))]
    private bool _isEditingReports;

    public bool IsShowingReports => !IsEditingReports;

    [ObservableProperty]
    private string _paymentsError = string.Empty;

    [ObservableProperty]
    private string _reportsError = string.Empty;

    [ObservableProperty]
    private bool _hasReports;

    [ObservableProperty]
    private bool _hasInstallments;

    #endregion

    public void OpenNew()
    {
        if (Data is not { } data)
            return;
        _editing = null;
        _id = FundModalViewModel.NextId("GRT-", NonprofitHubViewModel.BooksOf(data).Grants.Select(g => g.Id));
        Title = "Add grant".Translate();
        var today = NonprofitPack.Today;
        Fill(new Grant { Id = _id, StartDate = today, EndDate = today.AddYears(1).AddDays(-1), Stage = GrantStage.Applied });
        SelectedTab = DetailsTab;
        IsOpen = true;
    }

    public void OpenEdit(Grant grant, int tab)
    {
        _editing = grant;
        _id = grant.Id;
        Title = grant.Name;
        Fill(grant);
        SelectedTab = tab;
        IsOpen = true;
    }

    private void Fill(Grant grant)
    {
        if (Data is not { } data)
            return;
        var ledger = new NonprofitLedger(data);

        Name = grant.Name;
        NameError = string.Empty;
        DatesError = string.Empty;
        var funderIds = ledger.Books.Grants.Select(g => g.FunderId).Append(grant.FunderId).ToHashSet();
        Funders = data.Customers.Where(c => funderIds.Contains(c.Id) || !string.IsNullOrWhiteSpace(c.CompanyName))
            .OrderBy(c => c.Name).Select(c => new NamedOption { Id = c.Id, Name = c.Name }).ToList();
        Funder = Funders.FirstOrDefault(f => f.Id == grant.FunderId);
        FunderReference = grant.FunderReference ?? string.Empty;
        Funds = ledger.Books.Funds.Where(f => f.Kind == FundKind.Restricted && (!f.IsClosed || f.Id == grant.FundId))
            .Select(f => new NamedOption { Id = f.Id, Name = f.Name }).ToList();
        Fund = Funds.FirstOrDefault(f => f.Id == grant.FundId);
        AmountText = grant.Amount == 0 ? string.Empty : grant.Amount.ToString("N2", CultureInfo.CurrentCulture);
        StartDate = new DateTimeOffset(grant.StartDate);
        EndDate = new DateTimeOffset(grant.EndDate);
        StageIndex = (int)grant.Stage;
        DecisionExpected = grant.DecisionExpected is { } d ? new DateTimeOffset(d) : null;
        Contact = grant.Contact ?? string.Empty;
        Purpose = grant.Purpose ?? string.Empty;

        var budgeted = grant.Budget.Select(b => b.CategoryId).ToHashSet();
        Categories = data.Categories.Where(c => c.Type == CategoryType.Expense || budgeted.Contains(c.Id))
            .OrderBy(c => c.Name).Select(c => new NamedOption { Id = c.Id, Name = c.Name }).ToList();
        BudgetLines.Clear();
        foreach (var line in grant.Budget)
            BudgetLines.Add(new GrantBudgetLineEdit(Categories.FirstOrDefault(c => c.Id == line.CategoryId), Money(line.Amount), line.Note));
        Receipts = [new NamedOption { Name = "Not received yet".Translate() },
            ..data.Revenues.Where(r => r.GrantId == grant.Id).OrderBy(r => r.Date)
                .Select(r => new NamedOption { Id = r.Id, Name = "{0}, {1}".TranslateFormat(Day(r.Date), CurrencyService.Format(NonprofitLedger.AmountOf(r))) })];
        PaymentLines.Clear();
        foreach (var installment in grant.Installments.OrderBy(i => i.DueDate))
            PaymentLines.Add(new GrantInstallmentEdit(new DateTimeOffset(installment.DueDate), Money(installment.Amount), installment.Condition ?? string.Empty,
                Receipts.FirstOrDefault(r => r.Id != null && r.Id == installment.RevenueId) ?? Receipts[0]));
        ReportLines.Clear();
        foreach (var report in grant.Reports.OrderBy(r => r.PeriodEnd))
            ReportLines.Add(new GrantReportEdit(report));
        IsEditingBudget = IsEditingPayments = IsEditingReports = false;
        BudgetError = PaymentsError = ReportsError = string.Empty;
        OtherFrom = new DateTimeOffset(grant.StartDate);
        OtherTo = new DateTimeOffset(grant.EndDate);

        FillPeriods();
        FillInstallments();
        FillReports();
        _snapshot = Snapshot();
    }

    private static string Day(DateTime date) => DateFormatService.Format(date);

    private static string Money(decimal amount) => amount == 0 ? string.Empty : amount.ToString("N2", CultureInfo.CurrentCulture);

    private static decimal? Parse(string text) =>
        string.IsNullOrWhiteSpace(text) ? 0
        : decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value) && value >= 0 ? Math.Round(value, 2) : null;

    private static string KindName(GrantReportKind kind) => kind == GrantReportKind.Final ? "Final report".Translate() : "Interim report".Translate();

    /// <summary>The grant as the window shows it now, saved or not.</summary>
    private Grant Build() => new()
    {
        Id = _id,
        Name = Name.Trim(),
        FunderId = Funder?.Id ?? string.Empty,
        FunderReference = string.IsNullOrWhiteSpace(FunderReference) ? null : FunderReference.Trim(),
        FundId = Fund?.Id ?? string.Empty,
        Amount = Parse(AmountText) ?? 0,
        StartDate = StartDate?.Date ?? _editing?.StartDate ?? NonprofitPack.Today,
        EndDate = EndDate?.Date ?? _editing?.EndDate ?? NonprofitPack.Today,
        Stage = (GrantStage)StageIndex,
        DecisionExpected = StageIndex == (int)GrantStage.Applied ? DecisionExpected?.Date : null,
        Contact = string.IsNullOrWhiteSpace(Contact) ? null : Contact.Trim(),
        Purpose = string.IsNullOrWhiteSpace(Purpose) ? null : Purpose.Trim(),
        Budget = BudgetLines.Where(l => l.Category?.Id != null)
            .Select(l => new GrantBudgetLine { CategoryId = l.Category!.Id!, Amount = Parse(l.AmountText) ?? 0, Note = l.Note }).ToList(),
        Installments = PaymentLines.Select(p => new GrantInstallment
        {
            DueDate = p.Due?.Date ?? NonprofitPack.Today,
            Amount = Parse(p.AmountText) ?? 0,
            Condition = string.IsNullOrWhiteSpace(p.Condition) ? null : p.Condition.Trim(),
            RevenueId = p.Receipt?.Id
        }).ToList(),
        Reports = ReportLines.Select(r => r.ToReport()).ToList(),
        Notes = _editing?.Notes
    };

    private string Snapshot() => JsonSerializer.Serialize(Build());

    private void FillPeriods()
    {
        var grant = Build();
        var keep = Period as GrantPeriodOption;
        var periods = new List<NamedOption>();
        periods.AddRange(ReportLines.OrderBy(r => r.PeriodEnd).Select(r => new GrantPeriodOption
        {
            Report = r,
            Name = "{0}: {1} to {2}".TranslateFormat(KindName(r.Kind), Day(r.PeriodStart), Day(r.PeriodEnd))
        }));
        periods.Add(new GrantPeriodOption { Id = "all", Name = "Whole grant, {0} to {1}".TranslateFormat(Day(grant.StartDate), Day(grant.EndDate)) });
        periods.Add(new GrantPeriodOption { Id = "other", IsOther = true, Name = "Other dates".Translate() });
        Periods = periods;
        var kept = keep == null ? null
            : periods.OfType<GrantPeriodOption>().FirstOrDefault(p => keep.Report != null ? p.Report == keep.Report : p.Id == keep.Id);
        // The report being worked on next is the one a person opens the budget to check.
        Period = kept ?? periods.OfType<GrantPeriodOption>().FirstOrDefault(p => p.Report is { SentOn: null }) ?? periods[^2];
    }

    private (DateTime From, DateTime To) SelectedPeriod(Grant grant) => Period switch
    {
        GrantPeriodOption { Report: { } report } => (report.PeriodStart, report.PeriodEnd),
        GrantPeriodOption { IsOther: true } => (OtherFrom?.Date ?? grant.StartDate, OtherTo?.Date ?? grant.EndDate),
        _ => (grant.StartDate, grant.EndDate)
    };

    private void FillBudget()
    {
        if (Data is not { } data)
        {
            BudgetRows = [];
            HasBudget = false;
            return;
        }
        var grant = Build();
        var ledger = new NonprofitLedger(data);
        var (from, to) = SelectedPeriod(grant);
        var report = (Period as GrantPeriodOption)?.Report;
        _notesReport = null;
        IsReportPeriod = report != null;
        ReportNotes = report?.Explanation ?? string.Empty;
        _notesReport = report;
        var lines = ledger.BudgetAgainstActual(grant, from, to);
        BudgetRows = lines.Select(l => new GrantBudgetRow(l)).ToList();
        HasBudget = lines.Count > 0;
        var budget = lines.Sum(l => l.Budget);
        var toDate = lines.Sum(l => l.ToDate);
        BudgetTotal = CurrencyService.Format(budget);
        InPeriodTotal = CurrencyService.Format(lines.Sum(l => l.InPeriod));
        ToDateTotal = CurrencyService.Format(toDate);
        LeftTotal = CurrencyService.Format(budget - toDate);
        UsedTotal = budget == 0 ? "-" : (toDate / budget).ToString("0%", CultureInfo.CurrentCulture);
        var received = ledger.Received(grant, to);
        ReceivedText = CurrencyService.Format(received);
        SpentText = CurrencyService.Format(toDate);
        UnspentText = CurrencyService.Format(received - toDate);
        var over = lines.Where(l => l.Left < 0).ToList();
        BudgetNote = over.Count == 0
            ? string.Empty
            : "{0} is over its budget. Most funders ask for the reason in the report, and some for approval before moving money between lines.".TranslateFormat(string.Join(", ", over.Select(l => l.CategoryId == null ? "Not in the budget".Translate() : l.Label)));
        BudgetLinesTotal = "Lines add up to {0}".TranslateFormat(CurrencyService.Format(grant.Budget.Sum(b => b.Amount)));
    }

    private void FillInstallments()
    {
        if (Data is not { } data)
            return;
        Installments = PaymentLines.OrderBy(p => p.Due).Select(p =>
        {
            var revenue = p.Receipt?.Id is { } id ? data.Revenues.FirstOrDefault(r => r.Id == id) : null;
            return new GrantInstallmentRow(p.Due is { } due ? Day(due.Date) : "-", CurrencyService.Format(Parse(p.AmountText) ?? 0), p.Condition,
                revenue != null ? "Received {0}".TranslateFormat(Day(revenue.Date)) : "Expected".Translate(), revenue != null);
        }).ToList();
        HasInstallments = PaymentLines.Count > 0;
        InstallmentsTotal = CurrencyService.Format(PaymentLines.Sum(p => Parse(p.AmountText) ?? 0));
    }

    private void FillReports()
    {
        var today = NonprofitPack.Today;
        Reports = ReportLines.OrderBy(r => r.DueDate).Select(r => new GrantReportRow(r, KindName(r.Kind),
            "{0} to {1}".TranslateFormat(Day(r.PeriodStart), Day(r.PeriodEnd)), Day(r.DueDate),
            r.SentOn is { } sent ? "Sent {0}".TranslateFormat(Day(sent))
            : r.DueDate.Date < today ? "Overdue".Translate()
            : "Due in {0} days".TranslateFormat((r.DueDate.Date - today).Days),
            r.SentOn != null, r.SentOn == null && r.DueDate.Date <= today.AddDays(GrantsPageViewModel.ReportWarningDays))).ToList();
        HasReports = ReportLines.Count > 0;
    }

    #region Editing the budget, payments and reports

    [RelayCommand]
    private void EditBudget()
    {
        if (BudgetLines.Count == 0)
            AddBudgetLine();
        IsEditingBudget = true;
    }

    [RelayCommand]
    private void AddBudgetLine()
    {
        var used = BudgetLines.Select(l => l.Category?.Id).ToHashSet();
        BudgetLines.Add(new GrantBudgetLineEdit(Categories.FirstOrDefault(c => !used.Contains(c.Id)), string.Empty, null));
    }

    [RelayCommand]
    private void RemoveBudgetLine(GrantBudgetLineEdit? line)
    {
        if (line != null)
            BudgetLines.Remove(line);
    }

    [RelayCommand]
    private void DoneBudget()
    {
        if (!CheckBudget())
            return;
        IsEditingBudget = false;
        FillBudget();
    }

    private bool CheckBudget()
    {
        var categories = BudgetLines.Select(l => l.Category?.Id).ToList();
        BudgetError = categories.Any(c => c == null) ? "Pick a category for each budget line.".Translate()
            : categories.Distinct().Count() != categories.Count ? "Each category can have one budget line.".Translate()
            : BudgetLines.Any(l => Parse(l.AmountText) == null) ? "Enter each line's budget as an amount of zero or more.".Translate()
            : string.Empty;
        return BudgetError.Length == 0;
    }

    [RelayCommand]
    private void EditPayments()
    {
        if (PaymentLines.Count == 0)
            AddPayment();
        IsEditingPayments = true;
    }

    [RelayCommand]
    private void AddPayment()
    {
        var last = PaymentLines.Select(p => p.Due).Max() ?? StartDate;
        var due = PaymentLines.Count == 0 ? StartDate : last?.AddMonths(3);
        var left = (Parse(AmountText) ?? 0) - PaymentLines.Sum(p => Parse(p.AmountText) ?? 0);
        PaymentLines.Add(new GrantInstallmentEdit(due, left > 0 ? Money(left) : string.Empty, string.Empty, Receipts[0]));
    }

    [RelayCommand]
    private void RemovePayment(GrantInstallmentEdit? line)
    {
        if (line != null)
            PaymentLines.Remove(line);
    }

    [RelayCommand]
    private void DonePayments()
    {
        if (!CheckPayments())
            return;
        IsEditingPayments = false;
        FillInstallments();
    }

    private bool CheckPayments()
    {
        var linked = PaymentLines.Where(p => p.Receipt?.Id != null).Select(p => p.Receipt!.Id).ToList();
        PaymentsError = PaymentLines.Any(p => p.Due == null) ? "Give each payment the date it is due.".Translate()
            : PaymentLines.Any(p => Parse(p.AmountText) is not > 0) ? "Enter an amount for each payment.".Translate()
            : linked.Distinct().Count() != linked.Count ? "A revenue record can be the receipt of one payment only.".Translate()
            : string.Empty;
        return PaymentsError.Length == 0;
    }

    [RelayCommand]
    private void EditReports()
    {
        if (ReportLines.Count == 0)
            AddReport();
        IsEditingReports = true;
    }

    [RelayCommand]
    private void AddReport()
    {
        var start = StartDate?.Date ?? NonprofitPack.Today;
        var end = EndDate?.Date ?? start.AddYears(1).AddDays(-1);
        if (ReportLines.Count > 0)
            start = ReportLines.Max(r => r.PeriodEnd).AddDays(1);
        if (start > end)
            start = end;
        ReportLines.Add(new GrantReportEdit(new GrantReport
        {
            Kind = GrantReportKind.Final,
            PeriodStart = start,
            PeriodEnd = end,
            DueDate = end.AddDays(30)
        }));
    }

    [RelayCommand]
    private void RemoveReport(GrantReportEdit? line)
    {
        if (line != null)
            ReportLines.Remove(line);
    }

    [RelayCommand]
    private void DoneReports()
    {
        if (!CheckReports())
            return;
        IsEditingReports = false;
        FillReports();
        FillPeriods();
    }

    private bool CheckReports()
    {
        ReportsError = ReportLines.Any(r => r.From == null || r.To == null || r.Due == null) ? "Give each report its period and the date it is due.".Translate()
            : ReportLines.Any(r => r.From > r.To) ? "A report's period has to start before it ends.".Translate()
            : string.Empty;
        return ReportsError.Length == 0;
    }

    /// <summary>Marks a report sent to the funder today, or takes the mark off again.</summary>
    [RelayCommand]
    private void ToggleSent(GrantReportRow? row)
    {
        if (row == null)
            return;
        row.Edit.SentOn = row.Edit.SentOn == null ? NonprofitPack.Today : null;
        FillReports();
    }

    #endregion

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (Snapshot() != _snapshot && !await ConfirmDiscardEditsAsync())
            return;
        IsOpen = false;
    }

    [RelayCommand]
    private void Save()
    {
        if (Data is not { } data)
            return;
        NameError = string.IsNullOrWhiteSpace(Name) ? "Give the grant a name.".Translate() : string.Empty;
        DatesError = StartDate != null && EndDate != null && EndDate < StartDate ? "The grant has to start before it ends.".Translate() : string.Empty;
        if (NameError.Length > 0 || DatesError.Length > 0)
        {
            SelectedTab = DetailsTab;
            return;
        }
        if (!CheckBudget())
        {
            IsEditingBudget = true;
            SelectedTab = BudgetTab;
            return;
        }
        if (!CheckPayments())
        {
            IsEditingPayments = true;
            SelectedTab = PaymentsTab;
            return;
        }
        if (!CheckReports())
        {
            IsEditingReports = true;
            SelectedTab = PaymentsTab;
            return;
        }

        var grant = Build();
        var adding = _editing == null;
        changes.Record(adding ? $"Add grant '{grant.Name}'" : $"Edit grant '{grant.Name}'", NonprofitPart.Grants, () =>
        {
            var grants = NonprofitHubViewModel.BooksOf(data).Grants;
            var at = grants.FindIndex(g => g.Id == grant.Id);
            if (at >= 0)
                grants[at] = grant;
            else
                grants.Add(grant);
        });
        IsOpen = false;
    }

    private bool CheckSigner(CompanyData data)
    {
        if (!string.IsNullOrWhiteSpace(data.Settings.Company.Nonprofit?.SignatoryName))
            return true;
        SetupRequested?.Invoke(this, EventArgs.Empty);
        return false;
    }

    /// <summary>Saves the funder's financial report as a PDF, for a report on the list or for any period chosen on the budget tab.</summary>
    [RelayCommand]
    private async Task MakeReportAsync(GrantReportRow? row)
    {
        if (Data is not { } data || !NonprofitPlan.Allows())
            return;
        var grant = Build();
        var edit = row?.Edit ?? (Period as GrantPeriodOption)?.Report;
        GrantReport report;
        if (edit != null)
            report = edit.ToReport();
        else
        {
            var (from, to) = SelectedPeriod(grant);
            if (from > to)
            {
                await App.ShowErrorDialogAsync("Make report".Translate(), "The period has to start before it ends.".Translate());
                return;
            }
            report = new GrantReport
            {
                Kind = to.Date >= grant.EndDate.Date ? GrantReportKind.Final : GrantReportKind.Interim,
                PeriodStart = from,
                PeriodEnd = to,
                DueDate = NonprofitPack.Today
            };
        }
        if (!CheckSigner(data))
            return;

        var saved = await SaveFileAsync("Save the grant report".Translate(), GrantReportPdf.FileName(grant, report), "pdf", "PDF",
            () => GrantReportPdf.Render(ReceiptIssuer.From(data.Settings, NonprofitSignature.Load(data)), new NonprofitLedger(data), grant, report, NonprofitPack.Today));
        if (!saved || edit is not { SentOn: null })
            return;
        if (await App.ConfirmDialogAsync("Report saved".Translate(), "Mark this report as sent to the funder today? Save the grant to keep the mark.".Translate(),
                "Mark sent".Translate(), "Not yet".Translate()))
        {
            edit.SentOn = NonprofitPack.Today;
            FillReports();
        }
    }

    /// <summary>Saves the budget against actual for the chosen period as a spreadsheet, for a funder who asks for the figures in their own template.</summary>
    [RelayCommand]
    private async Task ExportBudgetAsync()
    {
        if (Data is not { } data || !NonprofitPlan.Allows())
            return;
        var grant = Build();
        var (from, to) = SelectedPeriod(grant);
        var organization = ReceiptIssuer.From(data.Settings, null).Name;
        await SaveFileAsync("Export the budget against actual".Translate(), GrantBudgetWorkbook.FileName(grant, to), "xlsx", "Excel",
            () => GrantBudgetWorkbook.Write(new NonprofitLedger(data), grant, from, to, organization));
    }

    private static async Task<bool> SaveFileAsync(string title, string fileName, string extension, string kind, Func<byte[]> make)
    {
        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return false;
        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = fileName,
                DefaultExtension = extension,
                FileTypeChoices = [new FilePickerFileType(kind) { Patterns = ["*." + extension] }],
            });
            if (file == null)
                return false;
            var bytes = await Task.Run(make);
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);
            App.AddNotification("Success".Translate(), "Saved {0}.".TranslateFormat(file.Name), NotificationType.Success);
            return true;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.GrantReport");
            await App.ShowErrorDialogAsync("Error".Translate(), "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex)));
            return false;
        }
    }
}

/// <summary>A choice of period on the budget tab: one of the grant's reports, the whole grant, or dates the person picks.</summary>
public sealed class GrantPeriodOption : NamedOption
{
    public GrantReportEdit? Report { get; init; }

    public bool IsOther { get; init; }
}

/// <summary>One budget line of a grant against what was spent on it.</summary>
public class GrantBudgetRow(GrantBudgetFigure figure)
{
    public string Label => figure.CategoryId == null ? "Not in the budget".Translate() : figure.Label;

    public string BudgetText => figure.CategoryId == null ? "-" : CurrencyService.Format(figure.Budget);

    public string InPeriodText => CurrencyService.Format(figure.InPeriod);

    public string ToDateText => CurrencyService.Format(figure.ToDate);

    public string LeftText => figure.CategoryId == null ? "-" : CurrencyService.Format(figure.Left);

    public string UsedText => figure.Used is { } used ? used.ToString("0%", CultureInfo.CurrentCulture) : "-";

    public double UsedPercent => figure.Used is { } used ? (double)Math.Min(1m, used) * 100 : 0;

    public bool IsOver => figure.Left < 0;

    public bool IsWithin => !IsOver;
}

/// <summary>A budget line being edited.</summary>
public partial class GrantBudgetLineEdit(NamedOption? category, string amountText, string? note) : ObservableObject
{
    [ObservableProperty]
    private NamedOption? _category = category;

    [ObservableProperty]
    private string _amountText = amountText;

    public string? Note { get; } = note;
}

/// <summary>A payment from the funder being edited, with the revenue record it arrived as.</summary>
public partial class GrantInstallmentEdit(DateTimeOffset? due, string amountText, string condition, NamedOption? receipt) : ObservableObject
{
    [ObservableProperty]
    private DateTimeOffset? _due = due;

    [ObservableProperty]
    private string _amountText = amountText;

    [ObservableProperty]
    private string _condition = condition;

    [ObservableProperty]
    private NamedOption? _receipt = receipt;
}

/// <summary>A report to the funder being edited.</summary>
public partial class GrantReportEdit : ObservableObject
{
    public GrantReportEdit(GrantReport report)
    {
        _kindIndex = (int)report.Kind;
        _from = new DateTimeOffset(report.PeriodStart);
        _to = new DateTimeOffset(report.PeriodEnd);
        _due = new DateTimeOffset(report.DueDate);
        SentOn = report.SentOn;
        Explanation = report.Explanation;
    }

    public static IReadOnlyList<string> Kinds { get; } = ["Interim report".Translate(), "Final report".Translate()];

    [ObservableProperty]
    private int _kindIndex;

    [ObservableProperty]
    private DateTimeOffset? _from;

    [ObservableProperty]
    private DateTimeOffset? _to;

    [ObservableProperty]
    private DateTimeOffset? _due;

    public DateTime? SentOn { get; set; }

    public string? Explanation { get; set; }

    public GrantReportKind Kind => (GrantReportKind)KindIndex;

    public DateTime PeriodStart => From?.Date ?? DateTime.MinValue;

    public DateTime PeriodEnd => To?.Date ?? DateTime.MinValue;

    public DateTime DueDate => Due?.Date ?? DateTime.MinValue;

    public GrantReport ToReport() => new()
    {
        Kind = Kind,
        PeriodStart = PeriodStart,
        PeriodEnd = PeriodEnd,
        DueDate = DueDate,
        SentOn = SentOn,
        Explanation = string.IsNullOrWhiteSpace(Explanation) ? null : Explanation.Trim()
    };
}

public record GrantInstallmentRow(string DueText, string AmountText, string Condition, string StatusText, bool IsReceived)
{
    public bool IsExpected => !IsReceived;
}

public record GrantReportRow(GrantReportEdit Edit, string Name, string Covers, string DueText, string StatusText, bool IsSent, bool IsDueSoon)
{
    public bool IsLater => !IsSent && !IsDueSoon;

    public bool IsNotSent => !IsSent;
}
