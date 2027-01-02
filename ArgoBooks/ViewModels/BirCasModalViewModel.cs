using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A paper to send the RDO, with a Print button when Argo Books makes it.</summary>
public sealed class BirPaperRow(string title, string detail, IRelayCommand? print)
{
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public IRelayCommand? PrintCommand { get; } = print;
    public bool CanPrint => PrintCommand != null;
}

/// <summary>One book on the Books tab: how much is in it for the period, and its Print and Save buttons.</summary>
public sealed class BirBookRow(string title, string detail, IRelayCommand print, IRelayCommand save)
{
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public IRelayCommand PrintCommand { get; } = print;
    public IRelayCommand SaveCommand { get; } = save;
}

public sealed record BirAuditRow(string When, string Who, string Action, string Record, string Details);

public sealed record BirUserRow(string Name, string Role);

public sealed record BirSummaryRow(string Tin, string Name, string Taxable, string Vat);

/// <summary>A report on the Reports tab: what it is, when it is due and what it holds.</summary>
public sealed class BirReportRow(string title, string due, string detail, bool isLate, string? action, IRelayCommand? command)
{
    public string Title { get; } = title;
    public string Due { get; } = due;
    public string Detail { get; } = detail;
    public bool IsLate { get; } = isLate;
    public bool HasDue => Due.Length > 0;
    public string? ActionText { get; } = action;
    public IRelayCommand? Command { get; } = command;
    public bool HasAction => Command != null;

    /// <summary>The button that records the form as filed, shown until it is.</summary>
    public IRelayCommand? FiledCommand { get; init; }
    public bool HasFiledAction => FiledCommand != null;
}

/// <summary>The BIR CAS window for a Philippine company: Argo Books's registration as its computerized accounting system, the books, the audit trail and the reports BIR asks for.</summary>
public partial class BirCasModalViewModel : ViewModelBase, ICompanyWindow
{
    private const string Peso = "\u20b1";
    private readonly List<(DateTime From, DateTime To)> _periods = [];
    private bool _refreshing;

    /// <summary>The day the window counts as today.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>The name this computer's user signs the books with.</summary>
    public static string CurrentUser => BirSignIn.Who(Data, App.SettingsService?.GlobalSettings.BirUserName);

    private static string Money(decimal amount) => Peso + amount.ToString("#,##0.00", CultureInfo.InvariantCulture);

    private static string LongDate(DateTime date) => DateFormatService.Format(date);

    #region Window

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRegistration), nameof(ShowsBooks), nameof(ShowsAuditTrail), nameof(ShowsReports))]
    private int _tab;

    public bool ShowsRegistration => Tab == 0;
    public bool ShowsBooks => Tab == 1;
    public bool ShowsAuditTrail => Tab == 2;
    public bool ShowsReports => Tab == 3;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    public void Open() => Open(0);

    public void Open(int tab)
    {
        if (Data is not { } data)
            return;
        _refreshing = true;
        FillPeriods(data);
        _refreshing = false;
        Tab = tab;
        StatusMessage = string.Empty;
        Refresh();
        IsOpen = true;
    }

    /// <summary>Opens from a Due dates row: the books on the Books tab, the summary lists on Reports, a notice on Registration.</summary>
    public void OpenFor(DueDateRow row) =>
        Open(row.Id.StartsWith("bir-ph:books:", StringComparison.Ordinal) ? 1 : row.Id.StartsWith("bir-ph:slsp:", StringComparison.Ordinal) || row.Id.StartsWith("bir-ph:ewt-", StringComparison.Ordinal) ? 3 : 0);

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange() => Close();

    partial void OnTabChanged(int value) => StatusMessage = string.Empty;

    private void Refresh()
    {
        if (Data is not { } data)
            return;
        CompanyPhilippines ph = data.Settings.Company.Philippines ?? new CompanyPhilippines();
        Subtitle = "Argo Books as your computerized accounting system with the BIR: the papers to register it, the books it keeps and the reports it makes.".Translate();
        FillRegistration(data, ph);
        FillBooks(data, ph);
        FillAuditTrail(data);
        FillReports(data, ph);
    }

    private void Change(string description, Action<CompanyPhilippines> change)
    {
        if (Data is not { } data)
            return;
        CompanyPhilippines ph = data.Settings.Company.Philippines ??= new CompanyPhilippines();
        change(ph);
        App.CompanyManager?.MarkAsChanged();
        StatusMessage = description;
        Refresh();
    }

    #endregion

    #region Registration

    [ObservableProperty]
    private bool _isRegistered;

    [ObservableProperty]
    private string _registrationTitle = string.Empty;

    [ObservableProperty]
    private string _registrationText = string.Empty;

    [ObservableProperty]
    private string _tin = string.Empty;

    [ObservableProperty]
    private string _branchCode = string.Empty;

    [ObservableProperty]
    private string _rdo = string.Empty;

    [ObservableProperty]
    private string _rdoName = string.Empty;

    [ObservableProperty]
    private string _signatory = string.Empty;

    [ObservableProperty]
    private string _signatoryPosition = string.Empty;

    [ObservableProperty]
    private string _seriesFrom = string.Empty;

    [ObservableProperty]
    private string _seriesTo = string.Empty;

    [ObservableProperty]
    private string _acNumber = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _acIssuedOn;

    [ObservableProperty]
    private string _versionText = string.Empty;

    public ObservableCollection<BirPaperRow> Papers { get; } = [];

    public ObservableCollection<BirUserRow> Users { get; } = [];

    [ObservableProperty]
    private string _thisComputerText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChangeNotice))]
    private string _changeNoticeTitle = string.Empty;

    public bool HasChangeNotice => ChangeNoticeTitle.Length > 0;

    [ObservableProperty]
    private string _changeNoticeText = string.Empty;

    [ObservableProperty]
    private bool _isChangeNoticeSent;

    private void FillRegistration(CompanyData data, CompanyPhilippines ph)
    {
        BirCasRegistration cas = ph.Cas ?? new BirCasRegistration();
        IsRegistered = cas.AcNumber is { Length: > 0 };
        string tin = BirBooks.FormatTin(ph.Tin);
        Tin = tin.Length > 11 ? tin[..11] : tin;
        BranchCode = ph.BranchCode;
        Rdo = ph.Rdo ?? string.Empty;
        RdoName = ph.RdoName ?? string.Empty;
        Signatory = cas.Signatory ?? string.Empty;
        SignatoryPosition = cas.SignatoryPosition ?? string.Empty;
        SeriesFrom = cas.SeriesFrom;
        SeriesTo = cas.SeriesTo;
        AcNumber = cas.AcNumber ?? string.Empty;
        AcIssuedOn = cas.AcIssuedOn is { } issued ? new DateTimeOffset(issued) : null;
        VersionText = $"{BirHeader.SoftwareName} {cas.Version ?? AppInfo.VersionNumber}";

        if (IsRegistered)
        {
            RegistrationTitle = "Argo Books is your registered CAS".Translate();
            RegistrationText = "RDO {0} acknowledged it on {1}. Your invoices and books print the certificate number, so keep these details as they are.".TranslateFormat(
                string.Join(" ", new[] { ph.Rdo, ph.RdoName }.Where(p => !string.IsNullOrWhiteSpace(p))), cas.AcIssuedOn is { } on ? LongDate(on) : "-");
        }
        else
        {
            RegistrationTitle = "Register Argo Books with your RDO before you use it".Translate();
            RegistrationText = "Send the papers below through ORUS. The RDO issues an Acknowledgement Certificate within 3 working days, with no fee and no system demonstration. Then type its number here.".Translate();
        }

        Papers.Clear();
        string signer = Signatory.Length > 0 ? Signatory : "your authorised signatory".Translate();
        Papers.Add(new BirPaperRow("Sworn Statement (Annex C)".Translate(),
            "The BIR's own form. {0} fills it in with the details above and signs it before a notary.".TranslateFormat(signer), null));
        Papers.Add(new BirPaperRow("System description (Annex C-1)".Translate(),
            "What Argo Books is, who uses it, and the invoices, books and controls it has.".Translate(), PrintSystemDescriptionCommand));
        Papers.Add(new BirPaperRow("Standard requirements (Annex B)".Translate(),
            "The BIR's checklist, ticked item by item. Part VII of the system description has the answers for Argo Books.".Translate(), null));
        Papers.Add(new BirPaperRow("Sample invoice".Translate(),
            "Your latest Service Invoice as the buyer gets it.".Translate(), PrintSampleInvoiceCommand));
        Papers.Add(new BirPaperRow("Sample books".Translate(),
            "Last month's journals and General Ledger.".Translate(), PrintSampleBooksCommand));
        Papers.Add(new BirPaperRow("Audit trail".Translate(),
            "Every change made in the books last month, with who made it.".Translate(), PrintAuditTrailCommand));

        Users.Clear();
        foreach (BirUser user in cas.Users)
            Users.Add(new BirUserRow(user.Name, user.Role));
        ThisComputerText = "On this computer, changes and printouts are signed {0}.".TranslateFormat(CurrentUser);
        FillAccess(data, cas);

        BirSystemChange? notice = cas.ChangeNotices.FirstOrDefault();
        if (IsRegistered && notice != null)
        {
            IsChangeNoticeSent = notice.NotifiedOn != null;
            ChangeNoticeTitle = IsChangeNoticeSent
                ? "Your RDO was told about the withholding tax line on {0}".TranslateFormat(LongDate(notice.NotifiedOn!.Value))
                : "Tell your RDO about the withholding tax line by {0}".TranslateFormat(notice.DueBy is { } by ? LongDate(by) : "-");
            ChangeNoticeText = "Invoices now show the tax your customers withhold, as RR 6-2026 asks. BIR counts this as a limited change: a written notice is enough and your certificate stays valid.".Translate();
        }
        else
        {
            ChangeNoticeTitle = string.Empty;
            ChangeNoticeText = string.Empty;
        }
    }

    [RelayCommand]
    private void SaveRegistration() => Change("Saved your BIR registration.".Translate(), ph =>
    {
        ph.Tin = new string(Tin.Where(char.IsAsciiDigit).ToArray());
        ph.BranchCode = BranchCode.Trim();
        ph.Rdo = Rdo.Trim();
        ph.RdoName = RdoName.Trim();
        ph.Cas ??= new BirCasRegistration();
        ph.Cas.Signatory = Signatory.Trim();
        ph.Cas.SignatoryPosition = SignatoryPosition.Trim();
        ph.Cas.SeriesFrom = SeriesFrom.Trim();
        ph.Cas.SeriesTo = SeriesTo.Trim();
        ph.Cas.AcNumber = AcNumber.Trim().Length > 0 ? AcNumber.Trim() : null;
        ph.Cas.AcIssuedOn = AcIssuedOn?.Date;
        ph.Cas.Version ??= AppInfo.VersionNumber;
        if (ph.Cas.AcNumber != null && ph.Cas.AcIssuedOn < new DateTime(2026, 10, 16) && ph.Cas.ChangeNotices.Count == 0)
            ph.Cas.ChangeNotices.Add(BirPapers.WithholdingLineChange());
    });

    [RelayCommand]
    private void MarkNoticeSent() => Change("Marked the notice as sent.".Translate(), ph =>
    {
        if (ph.Cas?.ChangeNotices.FirstOrDefault() is { } notice)
            notice.NotifiedOn = Today;
    });

    private BirHeader Header(CompanyData data) => BirHeader.For(data, CurrentUser, DateTime.Now, AppInfo.VersionNumber);

    private (DateTime From, DateTime To) LastMonth()
    {
        var first = new DateTime(Today.Year, Today.Month, 1).AddMonths(-1);
        return (first, first.AddMonths(1).AddDays(-1));
    }

    [RelayCommand]
    private async Task PrintSystemDescriptionAsync()
    {
        if (Data is not { } data)
            return;
        StatusMessage = await SgPayrollFiles.SavePdfAsync("Save the system description".Translate(), "System description.pdf",
            () => BirPapers.SystemDescription(data, Header(data)), "Bir.SystemDescription") ?? string.Empty;
    }

    [RelayCommand]
    private async Task PrintSampleInvoiceAsync()
    {
        if (Data is not { } data)
            return;
        if (data.Invoices.OrderByDescending(i => i.IssueDate).FirstOrDefault() is not { } invoice)
        {
            StatusMessage = "Make an invoice first, then print it as the sample.".Translate();
            return;
        }

        string? path = await InvoicePdfService.SaveToDownloadsAsync(invoice, data);
        StatusMessage = path != null ? "Saved {0} in Downloads.".TranslateFormat(Path.GetFileName(path)) : string.Empty;
    }

    [RelayCommand]
    private async Task PrintSampleBooksAsync()
    {
        if (Data is not { } data)
            return;
        (DateTime from, DateTime to) = LastMonth();
        var books = new BirBooks(data, from, to);
        BirHeader header = Header(data);
        StatusMessage = await SgPayrollFiles.SavePdfAsync("Save the sample books".Translate(), $"Sample books {from:yyyy-MM}.pdf",
            () => BirDocuments.Pdf([.. BirDocuments.Books.Select(b => BirDocuments.Sheet(books, b))], header), "Bir.SampleBooks") ?? string.Empty;
    }

    [RelayCommand]
    private async Task PrintAuditTrailAsync()
    {
        if (Data is not { } data)
            return;
        (DateTime from, DateTime to) = ShowsAuditTrail && SelectedPeriodRange is { } range ? range : LastMonth();
        BirSheet sheet = BirDocuments.AuditTrail(data, from, to, CurrentUser);
        StatusMessage = await SgPayrollFiles.SavePdfAsync("Save the audit trail".Translate(), $"{sheet.FileName}.pdf",
            () => BirDocuments.Pdf(sheet, Header(data)), "Bir.AuditTrail") ?? string.Empty;
    }

    [RelayCommand]
    private async Task PrintChangeNoticeAsync()
    {
        if (Data is not { } data || data.Settings.Company.Philippines?.Cas?.ChangeNotices.FirstOrDefault() is not { } notice)
            return;
        StatusMessage = await SgPayrollFiles.SavePdfAsync("Save the notice".Translate(), "Notice of system change.pdf",
            () => BirPapers.ChangeNotice(data, Header(data), notice, Today), "Bir.ChangeNotice") ?? string.Empty;
    }

    #endregion

    #region Books

    public ObservableCollection<string> Years { get; } = [];

    [ObservableProperty]
    private string? _selectedYear;

    public ObservableCollection<string> PeriodNames { get; } = [];

    [ObservableProperty]
    private string? _selectedPeriod;

    public ObservableCollection<BirBookRow> BookRows { get; } = [];

    [ObservableProperty]
    private string _balanceText = string.Empty;

    [ObservableProperty]
    private string _orusTitle = string.Empty;

    [ObservableProperty]
    private string _orusText = string.Empty;

    [ObservableProperty]
    private bool _isOrusDone;

    private int Year => int.TryParse(SelectedYear, NumberStyles.None, CultureInfo.InvariantCulture, out int year) ? year : Today.AddMonths(-1).Year;

    private (DateTime From, DateTime To)? SelectedPeriodRange =>
        PeriodNames.IndexOf(SelectedPeriod ?? string.Empty) is var index and >= 0 && index < _periods.Count ? _periods[index] : null;

    partial void OnSelectedYearChanged(string? value)
    {
        if (_refreshing || Data is not { } data)
            return;
        _refreshing = true;
        FillPeriodNames(Year);
        _refreshing = false;
        Refresh();
    }

    partial void OnSelectedPeriodChanged(string? value)
    {
        if (!_refreshing)
            Refresh();
    }

    private void FillPeriods(CompanyData data)
    {
        Years.Clear();
        int last = Today.AddMonths(-1).Year;
        int first = data.Invoices.Select(i => i.IssueDate.Year).Concat(data.Expenses.Select(e => e.Date.Year)).DefaultIfEmpty(last).Min();
        for (int y = Math.Max(last, Today.Year); y >= Math.Min(first, last); y--)
            Years.Add(y.ToString(CultureInfo.InvariantCulture));
        SelectedYear = last.ToString(CultureInfo.InvariantCulture);
        FillPeriodNames(last);
    }

    private void FillPeriodNames(int year)
    {
        PeriodNames.Clear();
        _periods.Clear();
        _periods.Add((new DateTime(year, 1, 1), new DateTime(year, 12, 31)));
        PeriodNames.Add("Whole year".Translate());
        for (int month = 1; month <= 12; month++)
        {
            var start = new DateTime(year, month, 1);
            _periods.Add((start, start.AddMonths(1).AddDays(-1)));
            PeriodNames.Add(DateFormatService.MonthName(start));
        }

        var lastMonth = new DateTime(Today.Year, Today.Month, 1).AddMonths(-1);
        SelectedPeriod = lastMonth.Year == year ? PeriodNames[lastMonth.Month] : PeriodNames[0];
    }

    private void FillBooks(CompanyData data, CompanyPhilippines ph)
    {
        BookRows.Clear();
        if (SelectedPeriodRange is not { } range)
            return;
        var books = new BirBooks(data, range.From, range.To);
        foreach (BirBook book in BirDocuments.Books)
        {
            int count = BirDocuments.CountOf(books, book);
            string detail = book switch
            {
                BirBook.GeneralLedger => "{0} accounts".TranslateFormat(count),
                BirBook.GeneralJournal => "{0} entries".TranslateFormat(count),
                BirBook.SalesJournal => "{0} invoices · {1} output tax".TranslateFormat(count, Money(books.Sales.Sum(s => s.Vat))),
                BirBook.PurchaseJournal => "{0} purchases · {1} input tax".TranslateFormat(count, Money(books.Purchases.Sum(s => s.Vat))),
                BirBook.CashReceiptsJournal => "{0} collections · {1} received".TranslateFormat(count, Money(books.Receipts.Sum(r => r.Cash))),
                _ => "{0} payments · {1} paid out".TranslateFormat(count, Money(books.Disbursements.Sum(r => r.Cash))),
            };
            BirBook chosen = book;
            BookRows.Add(new BirBookRow(BookTitle(book), detail,
                new AsyncRelayCommand(() => PrintBookAsync(chosen)), new AsyncRelayCommand(() => SaveBookAsync(chosen))));
        }

        decimal debits = books.Entries.SelectMany(e => e.Postings).Sum(p => p.Debit);
        decimal credits = books.Entries.SelectMany(e => e.Postings).Sum(p => p.Credit);
        BalanceText = debits == credits
            ? "Debits and credits agree: {0} each.".TranslateFormat(Money(debits))
            : "Debits and credits differ by {0}. Check the entries before you print.".TranslateFormat(Money(Math.Abs(debits - credits)));

        int year = Year;
        BirBooksRegistration? done = ph.RegisteredBooks.FirstOrDefault(b => b.Year == year);
        IsOrusDone = done != null;
        DateTime due = PhBirDueDates.BooksDue(year);
        OrusTitle = done != null
            ? "Your {0} books were registered through ORUS on {1}".TranslateFormat(year, LongDate(done.RegisteredOn))
            : "Register your {0} books through ORUS by {1}".TranslateFormat(year, LongDate(due));
        OrusText = "BIR takes the books as .csv files, one for each book, not as PDF. Save them, then in ORUS choose Registration of Books of Accounts and upload them. Print the QR Code Stamp ORUS gives you and keep it with the books.".Translate();
    }

    private async Task PrintBookAsync(BirBook book)
    {
        if (Data is not { } data || SelectedPeriodRange is not { } range)
            return;
        BirSheet sheet = BirDocuments.Sheet(new BirBooks(data, range.From, range.To), book);
        StatusMessage = await SgPayrollFiles.SavePdfAsync("Save the book".Translate(), $"{sheet.FileName}.pdf",
            () => BirDocuments.Pdf(sheet, Header(data)), "Bir.Book") ?? string.Empty;
    }

    private async Task SaveBookAsync(BirBook book)
    {
        if (Data is not { } data || SelectedPeriodRange is not { } range)
            return;
        BirSheet sheet = BirDocuments.Sheet(new BirBooks(data, range.From, range.To), book);
        StatusMessage = await BirFiles.SaveCsvAsync([($"{sheet.FileName}.csv", sheet.Csv(Header(data)))]) ?? string.Empty;
    }

    [RelayCommand]
    private async Task SaveForOrusAsync()
    {
        if (Data is not { } data)
            return;
        int year = Year;
        var books = new BirBooks(data, new DateTime(year, 1, 1), new DateTime(year, 12, 31));
        BirHeader header = Header(data);
        StatusMessage = await BirFiles.SaveCsvAsync([.. BirDocuments.Books.Select(b => BirDocuments.Sheet(books, b)).Select(s => ($"{s.FileName}.csv", s.Csv(header)))]) ?? string.Empty;
    }

    [RelayCommand]
    private void MarkBooksRegistered()
    {
        int year = Year;
        Change("Marked the {0} books as registered.".TranslateFormat(year), ph =>
        {
            ph.RegisteredBooks.RemoveAll(b => b.Year == year);
            ph.RegisteredBooks.Add(new BirBooksRegistration { Year = year, RegisteredOn = Today });
        });
    }

    #endregion

    #region Audit trail

    public ObservableCollection<BirAuditRow> AuditRows { get; } = [];

    [ObservableProperty]
    private bool _hasNoAuditRows;

    private void FillAuditTrail(CompanyData data)
    {
        AuditRows.Clear();
        if (SelectedPeriodRange is not { } range)
            return;
        foreach (AuditEvent e in BirDocuments.AuditEvents(data, range.From, range.To).Reverse())
        {
            AuditRows.Add(new BirAuditRow(e.Timestamp.ToLocalTime().ToString("d MMM yyyy, h:mm tt", CultureInfo.InvariantCulture), e.By ?? CurrentUser,
                ActionShown(e), e.Description, BirDocuments.ChangesText(e)));
        }

        HasNoAuditRows = AuditRows.Count == 0;
    }

    private static string ActionShown(AuditEvent e) => BirDocuments.ActionText(e) switch
    {
        "Added" => "Added".Translate(),
        "Changed" => "Changed".Translate(),
        "Voided" => "Voided".Translate(),
        "Deleted" => "Deleted".Translate(),
        "Undone" => "Undone".Translate(),
        _ => "Redone".Translate(),
    };

    private static string BookTitle(BirBook book) => book switch
    {
        BirBook.GeneralJournal => "General Journal".Translate(),
        BirBook.GeneralLedger => "General Ledger".Translate(),
        BirBook.SalesJournal => "Sales Journal".Translate(),
        BirBook.PurchaseJournal => "Purchase Journal".Translate(),
        BirBook.CashReceiptsJournal => "Cash Receipts Journal".Translate(),
        _ => "Cash Disbursements Journal".Translate(),
    };

    #endregion

    #region Reports

    public ObservableCollection<BirReportRow> Reports { get; } = [];

    public ObservableCollection<BirSummaryRow> SummarySales { get; } = [];

    [ObservableProperty]
    private string _summaryTitle = string.Empty;

    [ObservableProperty]
    private bool _isSummaryOpen;

    private DateTime LastQuarter => new DateTime(Today.Year, ((Today.Month - 1) / 3 * 3) + 1, 1).AddMonths(-3);

    private void FillReports(CompanyData data, CompanyPhilippines ph)
    {
        Reports.Clear();
        DateTime quarter = LastQuarter;
        var list = new BirSummaryList(data, quarter);
        DateTime due = PhBirDueDates.SummaryListDue(quarter);
        string quarterName = $"{DateFormatService.QuarterName(quarter)} {quarter.Year}";
        string dueText = "Due {0}".TranslateFormat(LongDate(due));
        bool late = due < Today;

        Reports.Add(new BirReportRow("Summary List of Sales, {0}".TranslateFormat(quarterName), dueText,
            "{0} buyers · {1} VATable sales · {2} output tax".TranslateFormat(list.Sales.Count, Money(list.Sales.Sum(s => s.Taxable)), Money(list.Sales.Sum(s => s.Vat))),
            late, IsSummaryOpen ? "Hide the list".Translate() : "See the list".Translate(), ToggleSummaryCommand));
        Reports.Add(new BirReportRow("Summary List of Purchases, {0}".TranslateFormat(quarterName), dueText,
            "{0} suppliers · {1} VATable purchases · {2} input tax".TranslateFormat(list.Purchases.Count, Money(list.Purchases.Sum(s => s.Taxable)), Money(list.Purchases.Sum(s => s.Vat))),
            late, "Save for RELIEF".Translate(), SaveSummaryListsCommand));

        int year = quarter.Year;
        var yearBooks = new BirBooks(data, new DateTime(year, 1, 1), new DateTime(year, 12, 31));
        decimal withheld = yearBooks.Receipts.Sum(r => r.Withheld);
        int count = yearBooks.Receipts.Count(r => r.Withheld != 0);
        Reports.Add(WithholdingReport(data, year, withheld, count));
        Reports.Add(VoidReport(data, year));

        SummaryTitle = "Summary List of Sales, {0}: buyers and their totals".TranslateFormat(quarterName);
        SummarySales.Clear();
        foreach (BirSummaryLine line in list.Sales)
            SummarySales.Add(new BirSummaryRow(line.Tin, line.Name, Money(line.Taxable), Money(line.Vat)));
        FillWithholdingReports(data, quarter);
    }

    [RelayCommand]
    private void ToggleSummary()
    {
        IsSummaryOpen = !IsSummaryOpen;
        if (Data is { } data)
            FillReports(data, data.Settings.Company.Philippines ?? new CompanyPhilippines());
    }

    [RelayCommand]
    private Task SaveSummaryListsAsync() => SaveReliefAsync();

    #endregion
}
