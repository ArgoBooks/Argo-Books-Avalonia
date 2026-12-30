using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Core.Validation;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The TDS window: the TDS an Indian company took from suppliers' bills, the deposits that paid it, each quarter's Form 140 and each supplier's Form 131, and the TCS tab.</summary>
public partial class SupplierTdsModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _company;
    private readonly Func<DateTime> _today;
    private readonly Func<bool> _hasPremium;
    private readonly bool _ownBooks;
    private readonly List<int> _years = [];
    private bool _refreshing;
    private TdsQuarter? _filingQuarter;

    public SupplierTdsModalViewModel() : this(null, null, null)
    {
    }

    /// <param name="company">The books to show, which tests give; null shows the open company's.</param>
    /// <param name="today">The day the window is for; null is today.</param>
    /// <param name="hasPremium">Whether the plan makes the return file; null asks the app.</param>
    public SupplierTdsModalViewModel(Func<CompanyData?>? company, Func<DateTime>? today, Func<bool>? hasPremium)
    {
        _ownBooks = company != null;
        _company = company ?? (() => App.CompanyManager?.CompanyData);
        _today = today ?? (() => DateTime.Today);
        _hasPremium = hasPremium ?? (() => App.HasPremiumFeatures);
        Quarters = Enum.GetValues<TdsQuarter>().Select(q => QuarterName(SupplierTdsBook.Start(2026, q))).ToList();
    }

    private DateTime Today => _today().Date;

    #region Window

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeductedTab), nameof(IsDepositsTab), nameof(IsReturnsTab), nameof(IsCertificatesTab), nameof(IsTcsTab))]
    private int _tab;

    public bool IsDeductedTab => Tab == 0;

    public bool IsDepositsTab => Tab == 1;

    public bool IsReturnsTab => Tab == 2;

    public bool IsCertificatesTab => Tab == 3;

    public bool IsTcsTab => Tab == 4;

    /// <summary>True when the company collects TCS on its sales, or did, which shows the TCS tab.</summary>
    [ObservableProperty]
    private bool _showsTcsTab;

    [ObservableProperty]
    private string _tanText = string.Empty;

    public ObservableCollection<string> TaxYears { get; } = [];

    [ObservableProperty]
    private int _taxYearIndex = -1;

    private int SelectedYear => TaxYearIndex >= 0 && TaxYearIndex < _years.Count ? _years[TaxYearIndex] : SupplierTdsBook.QuarterOf(Today).TaxYear;

    public IReadOnlyList<string> Quarters { get; }

    [ObservableProperty]
    private int _quarterIndex;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    partial void OnTaxYearIndexChanged(int value)
    {
        if (!_refreshing && value >= 0)
            Refresh();
    }

    partial void OnQuarterIndexChanged(int value)
    {
        if (!_refreshing && value >= 0)
            Refresh();
    }

    /// <summary>Opens on the tax year and quarter of last month, which on 15 January is October to December.</summary>
    public void Open() => Open(0, null);

    /// <summary>Opens on the tab a Due dates row is about: a deposit, a Form 140 statement or the Form 131 certificates.</summary>
    public void OpenFor(DueDateRow row)
    {
        var id = row.Items.FirstOrDefault(i => i.Opens == SupplierTdsDueDates.Opens)?.Id ?? row.Id;
        var parts = id.Split(':');
        var tab = parts[0] == "tcs" ? 4 : parts.Length > 1 ? parts[1] switch { "form140" => 2, "form131" => 3, _ => 1 } : 1;
        int? year = null;
        if ((tab is 2 or 3 || parts.Length > 1 && parts[1] is "form143" or "form133") && parts.Length > 2 && int.TryParse(parts[2].Split('-')[0], out var statementYear))
            year = statementYear;
        else if (parts.Length > 2 && DateTime.TryParseExact(parts[2], "yyyy-MM", null, System.Globalization.DateTimeStyles.None, out var month))
            year = SupplierTdsBook.QuarterOf(month).TaxYear;
        Open(tab, year);
    }

    private void Open(int tab, int? year)
    {
        if (_company() is not { } data || !IndiaCompany.Is(data))
            return;

        var (lastMonthYear, lastMonthQuarter) = SupplierTdsBook.QuarterOf(SupplierTdsBook.MonthOf(Today).AddMonths(-1));
        _refreshing = true;
        FillYears(data);
        var shown = year ?? lastMonthYear;
        TaxYearIndex = Math.Max(0, _years.IndexOf(shown) is var index and >= 0 ? index : _years.IndexOf(lastMonthYear));
        QuarterIndex = (int)lastMonthQuarter - 1;
        _refreshing = false;

        Tab = tab;
        StatusMessage = string.Empty;
        CancelFiled();
        CancelTcsFiled();
        CancelResponsible();
        ClearPaymentForm();
        ClearTcsPaymentForm();
        Refresh();
        IsOpen = true;
    }

    /// <summary>Every tax year from the first bill that took TDS to this one, latest first.</summary>
    private void FillYears(CompanyData data)
    {
        var current = SupplierTdsBook.QuarterOf(Today).TaxYear;
        var dated = SupplierTdsBook.Bills(data).Select(b => b.Date).Concat(SalesTcsBook.Sales(data).Select(i => i.IssueDate))
            .Select(d => SupplierTdsBook.QuarterOf(d).TaxYear).ToList();
        var first = dated
            .Concat((data.SupplierTds?.Deposits ?? []).Concat(data.SupplierTds?.TcsDeposits ?? []).Select(d => SupplierTdsBook.QuarterOf(d.Month).TaxYear))
            .DefaultIfEmpty(current).Min();
        _years.Clear();
        TaxYears.Clear();
        for (var year = Math.Max(current, dated.DefaultIfEmpty(current).Max()); year >= first; year--)
        {
            _years.Add(year);
            TaxYears.Add(IndiaFinancialYear.NameOf(new DateTime(year, 4, 1)));
        }
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void OpenDueDates()
    {
        IsOpen = false;
        App.DueDatesModalViewModel?.Open(DueDateKind.Tds);
    }

    /// <summary>Shows the books as they stand, after any change.</summary>
    public void Refresh()
    {
        if (_company() is not { } data)
            return;

        var india = data.Settings.Company.India;
        TanText = IndianIds.IsTan(india?.Tan) ? "TAN {0}".TranslateFormat(IndianIds.Clean(india!.Tan)) : "No TAN yet".Translate();
        var year = SelectedYear;
        FillDeducted(data, year, (TdsQuarter)(QuarterIndex + 1));
        FillDeposits(data, year);
        FillReturns(data, year);
        FillCertificates(data, year);
        FillResponsible(data);
        FillTcs(data, year, (TdsQuarter)(QuarterIndex + 1));
    }

    #endregion

    #region Deducted

    public ObservableCollection<SupplierTdsBillRow> Bills { get; } = [];

    [ObservableProperty]
    private string _billsTotal = string.Empty;

    [ObservableProperty]
    private string _tdsTotal = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoBills))]
    private bool _hasBills;

    public bool HasNoBills => !HasBills;

    private void FillDeducted(CompanyData data, int year, TdsQuarter quarter)
    {
        Bills.Clear();
        var rows = SupplierTdsBook.Deducted(data, year, quarter);
        foreach (var row in rows)
        {
            Bills.Add(new SupplierTdsBillRow
            {
                Date = ShortDate(row.Date),
                Supplier = row.Supplier,
                Pan = row.Pan ?? "No PAN".Translate(),
                For = PaymentText(row.Payment, row.Rate) + (row.Deduction.Form141 ? " · " + "Form 141".Translate() : string.Empty),
                Bill = Amount(row.Base),
                Tds = Amount(row.Tds),
                PaidToGovernment = row.Tds <= 0 ? "Under the limit".Translate()
                    : row.PaidOn is { } paid ? ShortDate(paid)
                    : "Not paid yet".Translate(),
                PaidNote = row.TakenLater > 0 && row.LaterBillDate is { } later
                    ? "{0} taken on {1}".TranslateFormat(Rupees(row.TakenLater), ShortDate(later))
                    : string.Empty,
            });
        }
        HasBills = rows.Count > 0;
        BillsTotal = Amount(rows.Sum(r => r.Base));
        TdsTotal = Amount(rows.Sum(r => r.Tds));
    }

    /// <summary>What the supplier is paid for, with the rate: "Contract work 1%".</summary>
    public static string PaymentText(TdsPayment payment, decimal rate)
    {
        var percent = IndiaFieldText.Percent(rate);
        return payment switch
        {
            TdsPayment.ContractWork => "Contract work {0}".TranslateFormat(percent),
            TdsPayment.ProfessionalFees => "Professional fees {0}".TranslateFormat(percent),
            TdsPayment.TechnicalServices => "Technical services {0}".TranslateFormat(percent),
            TdsPayment.Commission => "Commission {0}".TranslateFormat(percent),
            TdsPayment.RentOfProperty => "Rent {0}".TranslateFormat(percent),
            TdsPayment.RentOfMachinery => "Machinery rent {0}".TranslateFormat(percent),
            _ => "Goods {0}".TranslateFormat(percent),
        };
    }

    #endregion

    #region Deposits

    public ObservableCollection<SupplierTdsMonthRow> Months { get; } = [];

    public ObservableCollection<SupplierTdsPaymentRow> Payments { get; } = [];

    public bool HasPayments => Payments.Count > 0;

    [ObservableProperty]
    private bool _hasForm141;

    public ObservableCollection<SupplierTdsDepositChoice> DepositChoices { get; } = [];

    public bool CanRecordPayment => DepositChoices.Count > 0;

    [ObservableProperty]
    private SupplierTdsDepositChoice? _depositChoice;

    [ObservableProperty]
    private DateTimeOffset? _paymentDate;

    [ObservableProperty]
    private string _paymentTax = string.Empty;

    [ObservableProperty]
    private string _paymentInterest = string.Empty;

    [ObservableProperty]
    private string _bsrCode = string.Empty;

    [ObservableProperty]
    private string _challanNumber = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPaymentError))]
    private string? _paymentError;

    public bool HasPaymentError => !string.IsNullOrEmpty(PaymentError);

    partial void OnDepositChoiceChanged(SupplierTdsDepositChoice? value)
    {
        if (value is { Left: > 0 } choice)
            PaymentTax = Amount(choice.Left);
    }

    private void FillDeposits(CompanyData data, int year)
    {
        Months.Clear();
        var months = SupplierTdsBook.DepositsTab(data, year, Today);
        foreach (var month in months)
        {
            Months.Add(new SupplierTdsMonthRow
            {
                Month = MonthText(month.Month),
                Form141Line = month.IsForm141 ? "Form 141: {0}".TranslateFormat(data.GetSupplier(month.Form141Supplier!)?.Name ?? string.Empty) : string.Empty,
                Tds = Amount(month.Tds),
                Due = month.Due is { } due ? ShortDate(due) : string.Empty,
                PaidOn = month.PaidOn is { } paid ? ShortDate(paid) : string.Empty,
                Bsr = string.Join(", ", month.Deposits.Select(d => d.BsrCode).Where(b => !string.IsNullOrEmpty(b)).Distinct()),
                Challan = string.Join(", ", month.Deposits.Select(d => d.ChallanNumber).Where(c => !string.IsNullOrEmpty(c))),
                Status = month.State switch
                {
                    TdsDepositState.Paid => "Paid".Translate(),
                    TdsDepositState.PaidLate => "Paid late".Translate(),
                    TdsDepositState.ToPay => "To pay".Translate(),
                    TdsDepositState.Overdue => "Overdue".Translate(),
                    TdsDepositState.Short => "{0} short".TranslateFormat(Rupees(month.Tds - month.Paid)),
                    _ => "Nothing taken".Translate(),
                },
                Tone = month.State switch
                {
                    TdsDepositState.Paid => IndiaTone.Good,
                    TdsDepositState.PaidLate or TdsDepositState.Short => IndiaTone.Warning,
                    TdsDepositState.ToPay => IndiaTone.Info,
                    TdsDepositState.Overdue => IndiaTone.Danger,
                    _ => IndiaTone.Neutral,
                },
            });
        }
        HasForm141 = months.Any(m => m.IsForm141);

        var start = new DateTime(year, 4, 1);
        var choices = months.Where(m => m.Tds > 0).Select(m => new SupplierTdsDepositChoice(
            m.Month, m.Form141Supplier,
            m.IsForm141 ? "{0}, Form 141: {1}".TranslateFormat(MonthText(m.Month), data.GetSupplier(m.Form141Supplier!)?.Name ?? string.Empty) : MonthText(m.Month),
            Math.Max(0m, m.Tds - m.Paid))).ToList();
        var chosen = DepositChoice;
        DepositChoices.Clear();
        foreach (var choice in choices)
            DepositChoices.Add(choice);
        DepositChoice = choices.FirstOrDefault(c => c.Month == chosen?.Month && c.Form141Supplier == chosen.Form141Supplier)
                        ?? choices.LastOrDefault(c => c.Left > 0) ?? choices.FirstOrDefault();
        OnPropertyChanged(nameof(CanRecordPayment));

        Payments.Clear();
        foreach (var deposit in (data.SupplierTds?.Deposits ?? []).Where(d => d.Month >= start && d.Month < start.AddYears(1)).OrderByDescending(d => d.Month).ThenBy(d => d.PaidOn))
        {
            var text = "{0}: {1} paid {2}".TranslateFormat(MonthText(deposit.Month), Rupees(deposit.Tax), ShortDate(deposit.PaidOn));
            if (deposit.Interest > 0)
                text += " · " + "interest {0}".TranslateFormat(Rupees(deposit.Interest));
            if (!string.IsNullOrEmpty(deposit.BsrCode))
                text += " · " + "BSR code {0}".TranslateFormat(deposit.BsrCode);
            if (!string.IsNullOrEmpty(deposit.ChallanNumber))
                text += " · " + "challan no. {0}".TranslateFormat(deposit.ChallanNumber);
            if (deposit.Form141Supplier is { } supplier)
                text += " · " + "Form 141: {0}".TranslateFormat(data.GetSupplier(supplier)?.Name ?? string.Empty);
            var kept = deposit;
            Payments.Add(new SupplierTdsPaymentRow(text, () => Change("Remove TDS payment".Translate(), d => SupplierTdsBook.RemoveDeposit(d, Find(d, kept)))));
        }
        OnPropertyChanged(nameof(HasPayments));
    }

    /// <summary>The deposit in the books that matches one shown, since an undo puts back copies.</summary>
    private static SupplierTdsDeposit Find(CompanyData data, SupplierTdsDeposit shown) =>
        data.SupplierTds?.Deposits.FirstOrDefault(d => d.Id == shown.Id) ?? shown;

    /// <summary>Keeps a payment of a month's TDS with the challan's BSR code and serial number, which the return quotes.</summary>
    [RelayCommand]
    private void RecordPayment()
    {
        PaymentError = null;
        var tax = IndiaTaxSummaryModalViewModel.ParseAmount(PaymentTax);
        var interest = string.IsNullOrWhiteSpace(PaymentInterest) ? 0m : IndiaTaxSummaryModalViewModel.ParseAmount(PaymentInterest);
        var bsr = BsrCode.Trim();
        var challan = ChallanNumber.Trim();
        if (DepositChoice is not { } month)
            PaymentError = "Choose the month the payment is for.".Translate();
        else if (PaymentDate is not { } date)
            PaymentError = "Choose the day you paid.".Translate();
        else if (date.Date > Today)
            PaymentError = "The day you paid can't be after today.".Translate();
        else if (tax is not > 0m || tax != decimal.Truncate(tax.Value))
            PaymentError = "Enter the TDS paid in whole rupees.".Translate();
        else if (interest is not >= 0m || interest != decimal.Truncate(interest.Value))
            PaymentError = "Enter the interest in whole rupees, or leave it empty.".Translate();
        else if (bsr.Length != 7 || !bsr.All(char.IsAsciiDigit))
            PaymentError = "The BSR code is the 7 digits on the challan.".Translate();
        else if (challan.Length is 0 or > 5 || !challan.All(char.IsAsciiDigit))
            PaymentError = "The challan no. is up to 5 digits on the challan.".Translate();
        if (PaymentError != null || DepositChoice is not { } chosen || PaymentDate is not { } paidOn)
            return;

        Change("Record TDS payment".Translate(), data => SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit
        {
            Month = chosen.Month,
            PaidOn = paidOn.Date,
            Tax = tax!.Value,
            Interest = interest!.Value,
            BsrCode = bsr,
            ChallanNumber = challan,
            Form141Supplier = chosen.Form141Supplier
        }));
        ClearPaymentForm();
    }

    private void ClearPaymentForm()
    {
        PaymentDate = null;
        PaymentInterest = string.Empty;
        BsrCode = string.Empty;
        ChallanNumber = string.Empty;
        PaymentError = null;
        PaymentTax = DepositChoice is { Left: > 0 } choice ? Amount(choice.Left) : string.Empty;
    }

    #endregion

    #region Quarterly returns

    public ObservableCollection<SupplierTdsQuarterRow> Returns { get; } = [];

    public ObservableCollection<string> FilingProblems { get; } = [];

    public bool HasFilingProblems => FilingProblems.Count > 0;

    [ObservableProperty]
    private bool _isMarkingFiled;

    [ObservableProperty]
    private string _markingFiledTitle = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _filedOn;

    [ObservableProperty]
    private string _token = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFilingError))]
    private string? _filingError;

    public bool HasFilingError => !string.IsNullOrEmpty(FilingError);

    private void FillReturns(CompanyData data, int year)
    {
        Returns.Clear();
        FilingProblems.Clear();
        foreach (var quarter in SupplierTdsBook.Returns(data, year, Today))
        {
            var name = QuarterName(quarter.Start);
            var late = quarter.IsLate && quarter.State is TdsReturnState.Ready or TdsReturnState.NotReady;
            Returns.Add(new SupplierTdsQuarterRow(
                () => CreateFileAsync(quarter.Quarter), () => StartFiled(quarter.Quarter), () => UnmarkFiled(quarter.Quarter))
            {
                Quarter = name,
                Due = ShortDate(quarter.Due),
                Payments = quarter.State == TdsReturnState.Open && quarter.Lines == 0 ? string.Empty : quarter.Lines.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Tds = quarter.State == TdsReturnState.Open && quarter.Lines == 0 ? string.Empty : Amount(quarter.Tds),
                Status = late ? "Overdue".Translate() : quarter.State switch
                {
                    TdsReturnState.Open => "Open".Translate(),
                    TdsReturnState.NothingTaken => "Nothing taken: no return needed".Translate(),
                    TdsReturnState.NotReady => "Needs fixing".Translate(),
                    TdsReturnState.Ready => "Ready".Translate(),
                    _ => "Filed".Translate(),
                },
                Tone = late ? IndiaTone.Danger : quarter.State switch
                {
                    TdsReturnState.NotReady => IndiaTone.Warning,
                    TdsReturnState.Ready => IndiaTone.Info,
                    TdsReturnState.Filed => IndiaTone.Good,
                    _ => IndiaTone.Neutral,
                },
                Detail = quarter.Filed is { } filed
                    ? "Filed {0} · token {1}".TranslateFormat(ShortDate(filed.FiledOn), filed.Token)
                    : string.Empty,
                CanCreateFile = quarter.State == TdsReturnState.Ready,
                CanMarkFiled = quarter.State == TdsReturnState.Ready,
                IsFiled = quarter.State == TdsReturnState.Filed,
            });

            foreach (var problem in quarter.Problems)
                FilingProblems.Add("{0}: {1}".TranslateFormat(name, ProblemText(problem)));
        }
        OnPropertyChanged(nameof(HasFilingProblems));
    }

    /// <summary>What to do about a problem with a quarter's statement, in a sentence.</summary>
    public static string ProblemText(TdsFilingProblem problem) => problem.Issue switch
    {
        TdsFilingIssue.NoTan => "Add the company's TAN in Edit Company.".Translate(),
        TdsFilingIssue.NoCompanyPan => "Add the company's PAN in Edit Company.".Translate(),
        TdsFilingIssue.NoResponsiblePerson => "Add the person responsible for TDS below.".Translate(),
        TdsFilingIssue.SupplierWithoutPan => "{0} has no PAN: TDS is 20%, and the return needs it marked.".TranslateFormat(problem.Supplier ?? string.Empty),
        TdsFilingIssue.SupplierPanMissing => "Add {0}'s PAN: their TDS was taken at the usual rate, so the return needs it.".TranslateFormat(problem.Supplier ?? string.Empty),
        TdsFilingIssue.NotPaid => "TDS for {0} isn't recorded as paid.".TranslateFormat(MonthText(problem.Month!.Value)),
        TdsFilingIssue.NoBsrCode => "The challan for {0} has no BSR code.".TranslateFormat(MonthText(problem.Month!.Value)),
        TdsFilingIssue.NoChallanNumber => "The challan for {0} has no challan number.".TranslateFormat(MonthText(problem.Month!.Value)),
        _ => problem.FileProblem switch
        {
            TdsProblem.DeductorName => "Add the company's name in Edit Company.".Translate(),
            TdsProblem.DeductorAddress or TdsProblem.ResponsibleAddress =>
                "The company's address needs a street, a city, a state and a 6-digit PIN code. Fix it in Edit Company.".Translate(),
            TdsProblem.DeductorPhone or TdsProblem.ResponsiblePhone => "Add the company's phone number in Edit Company.".Translate(),
            TdsProblem.NoEmail or TdsProblem.Email => "Add the company's email address in Edit Company.".Translate(),
            TdsProblem.DeductorGstin => "The GSTIN on the company's GST registration doesn't look right.".Translate(),
            TdsProblem.ChallanDate => "A challan is dated after today.".Translate(),
            _ => "The quarter's bills or challans break a rule of the file format ({0}).".TranslateFormat(problem.FileProblem?.ToString() ?? string.Empty),
        },
    };

    /// <summary>Saves the quarter's Form 140 as the text file the File Validation Utility checks.</summary>
    private async Task CreateFileAsync(TdsQuarter quarter)
    {
        StatusMessage = string.Empty;
        if (!_hasPremium())
        {
            App.OpenUpgradeModal("india-tds-file");
            return;
        }
        if (_company() is not { } data)
            return;

        var year = SelectedYear;
        var createdOn = DateOnly.FromDateTime(Today);
        var (statement, problems) = SupplierTdsBook.Build(data, year, quarter);
        if (statement == null || problems.Any(p => p.Blocks) || TdsStatementWriter.Check(statement, createdOn).Count > 0)
        {
            StatusMessage = "Fix the list under the table, then create the file.".Translate();
            return;
        }
        if (!TdsStatementWriter.Supports(TdsForm.Form140, year, quarter))
        {
            StatusMessage = "Argo Books can't make this quarter's file yet.".Translate();
            return;
        }

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;
        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the Form 140 file".Translate(),
                SuggestedFileName = TdsStatementWriter.FileName(statement),
                DefaultExtension = "txt",
                FileTypeChoices = [new FilePickerFileType("Text file".Translate()) { Patterns = ["*.txt"] }],
            });
            if (file == null)
                return;
            await File.WriteAllBytesAsync(file.Path.LocalPath, TdsStatementWriter.Write(statement, createdOn));
            StatusMessage = "Saved {0}. Check it with the File Validation Utility, then upload the .fvu file.".TranslateFormat(file.Name);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Tds.Form140File");
            StatusMessage = "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    private void StartFiled(TdsQuarter quarter)
    {
        _filingQuarter = quarter;
        MarkingFiledTitle = "Mark {0} as filed".TranslateFormat(QuarterName(SupplierTdsBook.Start(SelectedYear, quarter)));
        FiledOn = new DateTimeOffset(Today);
        Token = string.Empty;
        FilingError = null;
        IsMarkingFiled = true;
    }

    [RelayCommand]
    private void SaveFiled()
    {
        FilingError = null;
        if (_filingQuarter is not { } quarter)
            return;
        if (FiledOn is not { } filedOn)
            FilingError = "Choose the day you filed.".Translate();
        else if (filedOn.Date > Today)
            FilingError = "The day you filed can't be after today.".Translate();
        else if (!SupplierTdsBook.IsToken(Token))
            FilingError = "The token number is the 15 digits the portal gives once it accepts the return.".Translate();
        if (FilingError != null || FiledOn is not { } day)
            return;

        var year = SelectedYear;
        var token = Token;
        Change("Mark {0} as filed".TranslateFormat(QuarterName(SupplierTdsBook.Start(year, quarter))),
            data => SupplierTdsBook.MarkFiled(data, year, quarter, day.Date, token));
        CancelFiled();
    }

    [RelayCommand]
    private void CancelFiled()
    {
        IsMarkingFiled = false;
        _filingQuarter = null;
        FilingError = null;
    }

    private void UnmarkFiled(TdsQuarter quarter)
    {
        var year = SelectedYear;
        Change("Undo filing of {0}".TranslateFormat(QuarterName(SupplierTdsBook.Start(year, quarter))), data =>
        {
            if (SupplierTdsBook.Filed(data, year, quarter) is { } filed)
                SupplierTdsBook.UnmarkFiled(data, filed);
        });
    }

    #endregion

    #region Person responsible

    [ObservableProperty]
    private string _responsibleText = string.Empty;

    [ObservableProperty]
    private bool _isEditingResponsible;

    [ObservableProperty]
    private string _responsibleName = string.Empty;

    [ObservableProperty]
    private string _responsibleDesignation = string.Empty;

    [ObservableProperty]
    private string _responsiblePan = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResponsibleError))]
    private string? _responsibleError;

    public bool HasResponsibleError => !string.IsNullOrEmpty(ResponsibleError);

    private void FillResponsible(CompanyData data)
    {
        ResponsibleText = SupplierTdsBook.Responsible(data) is { } person && !string.IsNullOrWhiteSpace(person.Name)
            ? "Person responsible for TDS: {0}, {1} ({2})".TranslateFormat(person.Name, person.Designation, person.Pan)
            : "Each return names the person responsible for TDS. Add them before filing.".Translate();
    }

    [RelayCommand]
    private void EditResponsible()
    {
        var person = _company() is { } data ? SupplierTdsBook.Responsible(data) : null;
        ResponsibleName = person?.Name ?? string.Empty;
        ResponsibleDesignation = person?.Designation ?? string.Empty;
        ResponsiblePan = person?.Pan ?? string.Empty;
        ResponsibleError = null;
        IsEditingResponsible = true;
    }

    [RelayCommand]
    private void SaveResponsible()
    {
        ResponsibleError = null;
        if (string.IsNullOrWhiteSpace(ResponsibleName))
            ResponsibleError = "Enter the name of the person responsible.".Translate();
        else if (string.IsNullOrWhiteSpace(ResponsibleDesignation))
            ResponsibleError = "Enter their position, such as Proprietor, Partner or Director.".Translate();
        else if (!IndianIds.IsPan(ResponsiblePan))
            ResponsibleError = IndianIds.PanMessage.Translate();
        if (ResponsibleError != null)
            return;

        var person = new TdsResponsibleDetails { Name = ResponsibleName.Trim(), Designation = ResponsibleDesignation.Trim(), Pan = IndianIds.Clean(ResponsiblePan) };
        Change("Change the person responsible for TDS".Translate(), data =>
        {
            var company = data.Settings.Company;
            company.India ??= new CompanyIndia();
            company.India.TdsResponsible = person;
        });
        IsEditingResponsible = false;
    }

    [RelayCommand]
    private void CancelResponsible()
    {
        IsEditingResponsible = false;
        ResponsibleError = null;
    }

    #endregion

    #region Certificates

    public ObservableCollection<SupplierTdsCertificateRowViewModel> Certificates { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoCertificates))]
    private bool _hasCertificates;

    public bool HasNoCertificates => !HasCertificates;

    private void FillCertificates(CompanyData data, int year)
    {
        Certificates.Clear();
        foreach (var row in SupplierTdsBook.Certificates(data, year, Today))
        {
            Certificates.Add(new SupplierTdsCertificateRowViewModel(
                () => Change("Mark certificate as sent".Translate(), d => SupplierTdsBook.MarkSent(d, row.TaxYear, row.Quarter, row.SupplierId, Today)),
                () => Change("Mark certificate as not sent".Translate(), d =>
                {
                    if (d.SupplierTds?.Certificates.FirstOrDefault(c => c.TaxYear == row.TaxYear && c.Quarter == (int)row.Quarter && c.SupplierId == row.SupplierId) is { } sent)
                        SupplierTdsBook.UnmarkSent(d, sent);
                }))
            {
                Quarter = QuarterName(SupplierTdsBook.Start(row.TaxYear, row.Quarter)),
                Supplier = row.Supplier,
                Tds = Amount(row.Tds),
                GiveBy = ShortDate(row.Due),
                Status = row.State switch
                {
                    TdsCertificateState.Sent => "Sent {0}".TranslateFormat(ShortDate(row.SentOn!.Value)),
                    TdsCertificateState.Ready => Today > row.Due ? "Overdue".Translate() : "Ready".Translate(),
                    _ => "Not ready".Translate(),
                },
                Tone = row.State switch
                {
                    TdsCertificateState.Sent => IndiaTone.Good,
                    TdsCertificateState.Ready => Today > row.Due ? IndiaTone.Danger : IndiaTone.Info,
                    _ => IndiaTone.Neutral,
                },
                CanMarkSent = row.State == TdsCertificateState.Ready,
                IsSent = row.State == TdsCertificateState.Sent,
            });
        }
        HasCertificates = Certificates.Count > 0;
    }

    #endregion

    #region Changes

    /// <summary>Makes a change to the books with one undo step, then shows the result.</summary>
    private void Change(string description, Action<CompanyData> change)
    {
        if (_company() is not { } data)
            return;

        var before = Saved.Of(data);
        change(data);
        SupplierTdsBook.Tidy(data);
        var after = Saved.Of(data);

        void Apply(Saved state)
        {
            state.Restore(data);
            Changed();
            if (IsOpen)
                Refresh();
        }

        Changed();
        HistoryFields.Note(HistoryFields.SupplierTdsChanges(before.Records, before.Responsible, after.Records, after.Responsible));
        App.UndoRedoManager.RecordAction(new DelegateAction(description, () => Apply(before), () => Apply(after)));
        Refresh();
    }

    private void Changed()
    {
        if (!_ownBooks)
            App.CompanyManager?.MarkAsChanged();
    }

    /// <summary>What the window changes, copied so an undo puts back exactly what was there.</summary>
    private sealed record Saved(SupplierTdsRecords? Records, TdsResponsibleDetails? Responsible)
    {
        public static Saved Of(CompanyData data) =>
            new(data.SupplierTds?.Copy(), data.Settings.Company.India?.TdsResponsible is { } person ? person with { } : null);

        public void Restore(CompanyData data)
        {
            data.SupplierTds = Records?.Copy();
            if (data.Settings.Company.India is { } india)
                india.TdsResponsible = Responsible is { } person ? person with { } : null;
        }
    }

    #endregion

    #region Writing figures

    private static string Amount(decimal amount) => IndiaTaxSummaryModalViewModel.Amount(amount);

    private static string Rupees(decimal amount) => IndiaTaxSummaryModalViewModel.Rupees(amount);

    private static string ShortDate(DateTime date) => IndiaTaxSummaryModalViewModel.ShortDate(date);

    /// <summary>A month with its year: December 2026.</summary>
    private static string MonthText(DateTime month) => $"{IndiaTaxSummaryModalViewModel.Show(DueText.Month(month))} {month.Year}";

    /// <summary>A quarter of the tax year: Oct–Dec.</summary>
    private static string QuarterName(DateTime start) => IndiaTaxSummaryModalViewModel.Show(DueText.Quarter(start));

    #endregion
}

/// <summary>A bill on the TDS window's Deducted tab.</summary>
public sealed class SupplierTdsBillRow
{
    public required string Date { get; init; }

    public required string Supplier { get; init; }

    public required string Pan { get; init; }

    public required string For { get; init; }

    public required string Bill { get; init; }

    public required string Tds { get; init; }

    public required string PaidToGovernment { get; init; }

    public string PaidNote { get; init; } = string.Empty;

    public bool HasPaidNote => PaidNote.Length > 0;
}

/// <summary>A month on the TDS window's Deposits tab: the monthly challan, or one supplier's Form 141.</summary>
public sealed class SupplierTdsMonthRow
{
    public required string Month { get; init; }

    public string Form141Line { get; init; } = string.Empty;

    public bool HasForm141Line => Form141Line.Length > 0;

    public required string Tds { get; init; }

    public string Due { get; init; } = string.Empty;

    public string PaidOn { get; init; } = string.Empty;

    public string Bsr { get; init; } = string.Empty;

    public string Challan { get; init; } = string.Empty;

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }
}

/// <summary>A month a payment can be recorded for, with the TDS still to pay for it.</summary>
public sealed record SupplierTdsDepositChoice(DateTime Month, string? Form141Supplier, string Label, decimal Left)
{
    public override string ToString() => Label;
}

/// <summary>A recorded payment of TDS to the government, which can be removed.</summary>
public sealed partial class SupplierTdsPaymentRow(string text, Action remove) : ObservableObject
{
    public string Text { get; } = text;

    [RelayCommand]
    private void Remove() => remove();
}

/// <summary>A quarter's Form 140 on the TDS window's Quarterly returns tab.</summary>
public sealed partial class SupplierTdsQuarterRow(Func<Task> createFile, Action markFiled, Action unmarkFiled) : ObservableObject
{
    public required string Quarter { get; init; }

    public required string Due { get; init; }

    public string Payments { get; init; } = string.Empty;

    public string Tds { get; init; } = string.Empty;

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }

    public string Detail { get; init; } = string.Empty;

    public bool HasDetail => Detail.Length > 0;

    public bool CanCreateFile { get; init; }

    public bool CanMarkFiled { get; init; }

    public bool IsFiled { get; init; }

    [RelayCommand]
    private Task CreateFile() => createFile();

    [RelayCommand]
    private void MarkFiled() => markFiled();

    [RelayCommand]
    private void UnmarkFiled() => unmarkFiled();
}

/// <summary>A supplier's Form 131 for a quarter on the TDS window's Certificates tab.</summary>
public sealed partial class SupplierTdsCertificateRowViewModel(Action markSent, Action unmarkSent) : ObservableObject
{
    public required string Quarter { get; init; }

    public required string Supplier { get; init; }

    public required string Tds { get; init; }

    public required string GiveBy { get; init; }

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }

    public bool CanMarkSent { get; init; }

    public bool IsSent { get; init; }

    [RelayCommand]
    private void MarkSent() => markSent();

    [RelayCommand]
    private void UnmarkSent() => unmarkSent();
}
