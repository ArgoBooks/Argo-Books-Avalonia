using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The TDS window's TCS tab: the TCS collected on sales in the quarter, the deposits that paid it, its Form 143 and each buyer's Form 133.</summary>
public partial class SupplierTdsModalViewModel
{
    private TdsQuarter? _tcsFilingQuarter;

    /// <summary>True while the TCS rates aren't confirmed, which shows the warning to check them before paying.</summary>
    public bool TcsRatesUnconfirmed => !IndiaTcs.IsCheckedAtSource;

    #region Collected

    public ObservableCollection<SalesTcsRow> TcsSales { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoTcsSales))]
    private bool _hasTcsSales;

    public bool HasNoTcsSales => !HasTcsSales;

    [ObservableProperty]
    private string _tcsFormLine = string.Empty;

    [ObservableProperty]
    private string _tcsReturnStatus = string.Empty;

    [ObservableProperty]
    private IndiaTone _tcsReturnTone;

    [ObservableProperty]
    private string _tcsReturnDetail = string.Empty;

    [ObservableProperty]
    private bool _canCreateTcsFile;

    [ObservableProperty]
    private bool _canMarkTcsFiled;

    [ObservableProperty]
    private bool _isTcsFiled;

    public ObservableCollection<string> TcsProblems { get; } = [];

    public bool HasTcsProblems => TcsProblems.Count > 0;

    [ObservableProperty]
    private string _tcsInvoiceCustomer = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<IndiaAmountLine> _tcsInvoiceTotals = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TcsFormSpan))]
    private bool _hasTcsInvoice;

    /// <summary>The Form 143 card takes the whole row while there is no invoice to show beside it.</summary>
    public int TcsFormSpan => HasTcsInvoice ? 1 : 3;

    private void FillTcs(CompanyData data, int year, TdsQuarter quarter)
    {
        ShowsTcsTab = SalesTcsBook.IsUsed(data);
        if (!ShowsTcsTab && Tab == 4)
            Tab = 0;

        TcsSales.Clear();
        var rows = SalesTcsBook.Collected(data, year, quarter);
        foreach (var row in rows)
        {
            TcsSales.Add(new SalesTcsRow
            {
                Date = DocumentDate(row.Date),
                Customer = row.Customer,
                Pan = row.Pan ?? "No PAN".Translate(),
                Goods = GoodsName(row.Tcs.Goods),
                Sale = Amount(row.Tcs.Base),
                Tcs = Amount(row.Tcs.Tcs),
                PaidToGovernment = row.PaidOn is { } paid ? DocumentDate(paid) : "Not paid yet".Translate(),
            });
        }
        HasTcsSales = rows.Count > 0;

        var start = SupplierTdsBook.Start(year, quarter);
        var form = SalesTcsBook.Return(data, year, quarter, Today);
        TcsFormLine = "Form 143 (was 27EQ) for {0}: due {1}.".TranslateFormat(QuarterName(start), DocumentDate(form.Due));
        var late = form.IsLate && form.State is TdsReturnState.Ready or TdsReturnState.NotReady;
        TcsReturnStatus = late ? "Overdue".Translate()
            : form.State is TdsReturnState.Ready or TdsReturnState.NotReady && form.Due == Today ? "Due today".Translate()
            : form.State switch
            {
                TdsReturnState.Open => "Open".Translate(),
                TdsReturnState.NothingTaken => "Nothing collected: no return needed".Translate(),
                TdsReturnState.NotReady => "Needs fixing".Translate(),
                TdsReturnState.Ready => "Ready".Translate(),
                _ => "Filed".Translate(),
            };
        TcsReturnTone = late ? IndiaTone.Danger : form.State switch
        {
            TdsReturnState.NotReady => IndiaTone.Warning,
            TdsReturnState.Ready => form.Due == Today ? IndiaTone.Warning : IndiaTone.Info,
            TdsReturnState.Filed => IndiaTone.Good,
            _ => IndiaTone.Neutral,
        };
        TcsReturnDetail = form.Filed is { } filed ? "Filed {0} · token {1}".TranslateFormat(DocumentDate(filed.FiledOn), filed.Token) : string.Empty;
        CanCreateTcsFile = CanMarkTcsFiled = form.State == TdsReturnState.Ready;
        IsTcsFiled = form.State == TdsReturnState.Filed;
        TcsProblems.Clear();
        foreach (var problem in form.Problems)
            TcsProblems.Add(TcsProblemText(problem));
        OnPropertyChanged(nameof(HasTcsProblems));

        var latest = rows.Select(r => r.Invoice).Distinct().LastOrDefault();
        HasTcsInvoice = latest != null;
        TcsInvoiceCustomer = latest == null ? string.Empty : rows.Last().Customer;
        TcsInvoiceTotals = latest == null ? [] : SalesTcsBook.PaperTotals(data, latest).Select(line => new IndiaAmountLine
        {
            Name = line.Kind switch
            {
                TcsPaperLineKind.Taxable => "Taxable value".Translate(),
                TcsPaperLineKind.Gst => GstLine(line.Column, IndiaFieldText.Percent(line.Rate)),
                TcsPaperLineKind.Tcs => "TCS {0} ({1})".TranslateFormat(IndiaFieldText.Percent(line.Rate), GoodsName(line.Goods!.Value).ToLowerInvariant()),
                TcsPaperLineKind.RoundOff => "Round off".Translate(),
                _ => "Total".Translate(),
            },
            Amount = Amount(line.Amount),
            IsTotal = line.Kind == TcsPaperLineKind.Total,
        }).ToList();

        FillTcsDeposits(data, year);
        FillTcsCertificates(data, year);
    }

    private static string GstLine(string? column, string percent) => column switch
    {
        "CGST" => "CGST {0}".TranslateFormat(percent),
        "SGST" => "SGST {0}".TranslateFormat(percent),
        "UTGST" => "UTGST {0}".TranslateFormat(percent),
        _ => "IGST {0}".TranslateFormat(percent),
    };

    /// <summary>The goods' name in the TCS table: Scrap.</summary>
    public static string GoodsName(TcsGoods goods) => goods switch
    {
        TcsGoods.ForestProduce => "Forest produce".Translate(),
        TcsGoods.Minerals => "Minerals".Translate(),
        TcsGoods.MotorVehicle => "Motor vehicle".Translate(),
        TcsGoods.Timber => "Timber".Translate(),
        _ => "Scrap".Translate(),
    };

    /// <summary>What to do about a problem with a quarter's Form 143, in a sentence.</summary>
    private static string TcsProblemText(TdsFilingProblem problem) => problem.Issue switch
    {
        TdsFilingIssue.NoResponsiblePerson => "Add the person responsible for TDS on the Quarterly returns tab.".Translate(),
        TdsFilingIssue.SupplierWithoutPan => "{0} has no PAN: TCS is 5%, and the return marks it.".TranslateFormat(problem.Supplier ?? string.Empty),
        TdsFilingIssue.NotPaid => "TCS for {0} isn't recorded as paid.".TranslateFormat(MonthText(problem.Month!.Value)),
        _ => ProblemText(problem),
    };

    /// <summary>Saves the quarter's Form 143 as the text file the File Validation Utility checks.</summary>
    [RelayCommand]
    private async Task CreateTcsFileAsync()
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
        var quarter = (TdsQuarter)(QuarterIndex + 1);
        var createdOn = DateOnly.FromDateTime(Today);
        var (statement, problems) = SalesTcsBook.Build(data, year, quarter);
        if (statement == null || problems.Any(p => p.Blocks) || TdsStatementWriter.Check(statement, createdOn).Count > 0)
        {
            StatusMessage = "Fix the list under the return, then create the file.".Translate();
            return;
        }
        if (!TdsStatementWriter.Supports(TdsForm.Form143, year, quarter))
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
                Title = "Save the Form 143 file".Translate(),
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
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Tcs.Form143File");
            StatusMessage = "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    [ObservableProperty]
    private bool _isMarkingTcsFiled;

    // The two filing forms share the date and token boxes, so only one is open at a time.
    partial void OnIsMarkingFiledChanged(bool value)
    {
        if (value)
            CancelTcsFiled();
    }

    [RelayCommand]
    private void StartTcsFiled()
    {
        CancelFiled();
        _tcsFilingQuarter = (TdsQuarter)(QuarterIndex + 1);
        FiledOn = new DateTimeOffset(Today);
        Token = string.Empty;
        FilingError = null;
        IsMarkingTcsFiled = true;
    }

    [RelayCommand]
    private void SaveTcsFiled()
    {
        FilingError = null;
        if (_tcsFilingQuarter is not { } quarter)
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
        Change("Mark Form 143 for {0} as filed".TranslateFormat(QuarterName(SupplierTdsBook.Start(year, quarter))),
            data => SalesTcsBook.MarkFiled(data, year, quarter, day.Date, token));
        CancelTcsFiled();
    }

    [RelayCommand]
    private void CancelTcsFiled()
    {
        IsMarkingTcsFiled = false;
        _tcsFilingQuarter = null;
    }

    [RelayCommand]
    private void UnmarkTcsFiled()
    {
        var year = SelectedYear;
        var quarter = (TdsQuarter)(QuarterIndex + 1);
        Change("Undo filing of Form 143 for {0}".TranslateFormat(QuarterName(SupplierTdsBook.Start(year, quarter))), data =>
        {
            if (SalesTcsBook.Filed(data, year, quarter) is { } filed)
                SalesTcsBook.UnmarkFiled(data, filed);
        });
    }

    #endregion

    #region Deposits

    public ObservableCollection<SupplierTdsMonthRow> TcsMonths { get; } = [];

    [ObservableProperty]
    private bool _hasTcsMonths;

    public ObservableCollection<SupplierTdsPaymentRow> TcsPayments { get; } = [];

    public bool HasTcsPayments => TcsPayments.Count > 0;

    public ObservableCollection<SupplierTdsDepositChoice> TcsDepositChoices { get; } = [];

    public bool CanRecordTcsPayment => TcsDepositChoices.Count > 0;

    [ObservableProperty]
    private SupplierTdsDepositChoice? _tcsDepositChoice;

    [ObservableProperty]
    private DateTimeOffset? _tcsPaymentDate;

    [ObservableProperty]
    private string _tcsPaymentTax = string.Empty;

    [ObservableProperty]
    private string _tcsPaymentInterest = string.Empty;

    [ObservableProperty]
    private string _tcsBsrCode = string.Empty;

    [ObservableProperty]
    private string _tcsChallanNumber = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTcsPaymentError))]
    private string? _tcsPaymentError;

    public bool HasTcsPaymentError => !string.IsNullOrEmpty(TcsPaymentError);

    partial void OnTcsDepositChoiceChanged(SupplierTdsDepositChoice? value)
    {
        if (value is { Left: > 0 } choice)
            TcsPaymentTax = Amount(choice.Left);
    }

    private void FillTcsDeposits(CompanyData data, int year)
    {
        TcsMonths.Clear();
        var months = SalesTcsBook.DepositsTab(data, year, Today);
        foreach (var month in months)
        {
            TcsMonths.Add(new SupplierTdsMonthRow
            {
                Month = MonthText(month.Month),
                Tds = Amount(month.Tds),
                Due = month.Due is { } due ? DocumentDate(due) : string.Empty,
                PaidOn = month.PaidOn is { } paid ? DocumentDate(paid) : string.Empty,
                Bsr = string.Join(", ", month.Deposits.Select(d => d.BsrCode).Where(b => !string.IsNullOrEmpty(b)).Distinct()),
                Challan = string.Join(", ", month.Deposits.Select(d => d.ChallanNumber).Where(c => !string.IsNullOrEmpty(c))),
                Status = month.State switch
                {
                    TdsDepositState.Paid => "Paid".Translate(),
                    TdsDepositState.PaidLate => "Paid late".Translate(),
                    TdsDepositState.ToPay => "To pay".Translate(),
                    TdsDepositState.Overdue => "Overdue".Translate(),
                    TdsDepositState.Short => "{0} short".TranslateFormat(Rupees(month.Tds - month.Paid)),
                    _ => "Nothing collected".Translate(),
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
        HasTcsMonths = months.Count > 0;

        var choices = months.Where(m => m.Tds > 0).Select(m => new SupplierTdsDepositChoice(m.Month, null, MonthText(m.Month), Math.Max(0m, m.Tds - m.Paid))).ToList();
        var chosen = TcsDepositChoice;
        TcsDepositChoices.Clear();
        foreach (var choice in choices)
            TcsDepositChoices.Add(choice);
        TcsDepositChoice = choices.FirstOrDefault(c => c.Month == chosen?.Month) ?? choices.LastOrDefault(c => c.Left > 0) ?? choices.FirstOrDefault();
        OnPropertyChanged(nameof(CanRecordTcsPayment));

        var start = new DateTime(year, 4, 1);
        TcsPayments.Clear();
        foreach (var deposit in (data.SupplierTds?.TcsDeposits ?? []).Where(d => d.Month >= start && d.Month < start.AddYears(1)).OrderByDescending(d => d.Month).ThenBy(d => d.PaidOn))
        {
            var text = "{0}: {1} paid {2}".TranslateFormat(MonthText(deposit.Month), Rupees(deposit.Tax), DocumentDate(deposit.PaidOn));
            if (deposit.Interest > 0)
                text += " · " + "interest {0}".TranslateFormat(Rupees(deposit.Interest));
            if (!string.IsNullOrEmpty(deposit.BsrCode))
                text += " · " + "BSR code {0}".TranslateFormat(deposit.BsrCode);
            if (!string.IsNullOrEmpty(deposit.ChallanNumber))
                text += " · " + "challan no. {0}".TranslateFormat(deposit.ChallanNumber);
            var kept = deposit;
            TcsPayments.Add(new SupplierTdsPaymentRow(text, () => Change("Remove TCS payment".Translate(),
                d => SalesTcsBook.RemoveDeposit(d, d.SupplierTds?.TcsDeposits.FirstOrDefault(t => t.Id == kept.Id) ?? kept))));
        }
        OnPropertyChanged(nameof(HasTcsPayments));
    }

    /// <summary>Keeps a payment of a month's TCS with the challan's BSR code and serial number, which Form 143 quotes.</summary>
    [RelayCommand]
    private void RecordTcsPayment()
    {
        TcsPaymentError = null;
        var tax = IndiaTaxSummaryModalViewModel.ParseAmount(TcsPaymentTax);
        var interest = string.IsNullOrWhiteSpace(TcsPaymentInterest) ? 0m : IndiaTaxSummaryModalViewModel.ParseAmount(TcsPaymentInterest);
        var bsr = TcsBsrCode.Trim();
        var challan = TcsChallanNumber.Trim();
        if (TcsDepositChoice == null)
            TcsPaymentError = "Choose the month the payment is for.".Translate();
        else if (TcsPaymentDate is not { } date)
            TcsPaymentError = "Choose the day you paid.".Translate();
        else if (date.Date > Today)
            TcsPaymentError = "The day you paid can't be after today.".Translate();
        else if (tax is not > 0m || tax != decimal.Truncate(tax.Value))
            TcsPaymentError = "Enter the TCS paid in whole rupees.".Translate();
        else if (interest is not >= 0m || interest != decimal.Truncate(interest.Value))
            TcsPaymentError = "Enter the interest in whole rupees, or leave it empty.".Translate();
        else if (bsr.Length != 7 || !bsr.All(char.IsAsciiDigit))
            TcsPaymentError = "The BSR code is the 7 digits on the challan.".Translate();
        else if (challan.Length is 0 or > 5 || !challan.All(char.IsAsciiDigit))
            TcsPaymentError = "The challan no. is up to 5 digits on the challan.".Translate();
        if (TcsPaymentError != null || TcsDepositChoice is not { } chosen || TcsPaymentDate is not { } paidOn)
            return;

        Change("Record TCS payment".Translate(), data => SalesTcsBook.AddDeposit(data, new SupplierTdsDeposit
        {
            Month = chosen.Month,
            PaidOn = paidOn.Date,
            Tax = tax!.Value,
            Interest = interest!.Value,
            BsrCode = bsr,
            ChallanNumber = challan
        }));
        ClearTcsPaymentForm();
    }

    private void ClearTcsPaymentForm()
    {
        TcsPaymentDate = null;
        TcsPaymentInterest = string.Empty;
        TcsBsrCode = string.Empty;
        TcsChallanNumber = string.Empty;
        TcsPaymentError = null;
        TcsPaymentTax = TcsDepositChoice is { Left: > 0 } choice ? Amount(choice.Left) : string.Empty;
    }

    #endregion

    #region Certificates

    public ObservableCollection<SupplierTdsCertificateRowViewModel> TcsCertificates { get; } = [];

    [ObservableProperty]
    private bool _hasTcsCertificates;

    private void FillTcsCertificates(CompanyData data, int year)
    {
        TcsCertificates.Clear();
        foreach (var row in SalesTcsBook.Certificates(data, year, Today))
        {
            TcsCertificates.Add(new SupplierTdsCertificateRowViewModel(
                () => Change("Mark certificate as sent".Translate(), d => SalesTcsBook.MarkSent(d, row.TaxYear, row.Quarter, row.CustomerId, Today)),
                () => Change("Mark certificate as not sent".Translate(), d =>
                {
                    if (d.SupplierTds?.TcsCertificates.FirstOrDefault(c => c.TaxYear == row.TaxYear && c.Quarter == (int)row.Quarter && c.CustomerId == row.CustomerId) is { } sent)
                        SalesTcsBook.UnmarkSent(d, sent);
                }))
            {
                Quarter = QuarterName(SupplierTdsBook.Start(row.TaxYear, row.Quarter)),
                Supplier = row.Customer,
                Tds = Amount(row.Tcs),
                GiveBy = DocumentDate(row.Due),
                Status = row.State switch
                {
                    TdsCertificateState.Sent => "Sent {0}".TranslateFormat(DocumentDate(row.SentOn!.Value)),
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
        HasTcsCertificates = TcsCertificates.Count > 0;
    }

    #endregion
}

/// <summary>A kind of goods on a sale on the TDS window's TCS tab.</summary>
public sealed class SalesTcsRow
{
    public required string Date { get; init; }

    public required string Customer { get; init; }

    public required string Pan { get; init; }

    public required string Goods { get; init; }

    public required string Sale { get; init; }

    public required string Tcs { get; init; }

    public required string PaidToGovernment { get; init; }
}
