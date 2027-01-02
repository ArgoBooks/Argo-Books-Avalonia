using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public enum FrenchPeriodChip
{
    Accepted,
    Waiting,
    Open,
    Rejected
}

/// <summary>One period of e-reporting in the window's list, with where it stands.</summary>
public sealed partial class FrenchPeriodRow(FrenchReportPeriod period, string title, string detail, string state, FrenchPeriodChip chip,
    FrenchReportSubmission? submission) : ObservableObject
{
    public FrenchReportPeriod Period { get; } = period;
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public string State { get; } = state;
    public FrenchPeriodChip Chip { get; } = chip;
    public FrenchReportSubmission? Submission { get; } = submission;
    public bool IsAccepted => Chip == FrenchPeriodChip.Accepted;
    public bool IsWaiting => Chip == FrenchPeriodChip.Waiting;
    public bool IsRejected => Chip == FrenchPeriodChip.Rejected;

    [ObservableProperty]
    private bool _isSelected;
}

public sealed record FrenchReportTile(string Value, string Label, string Detail);

/// <summary>One row of a report table: three text columns on the left and three amounts on the right.</summary>
public sealed record FrenchReportRow(string A, string B, string C, string D, string E, string F, bool IsTotal = false);

public sealed record FrenchReportTable(string Title, string Hint, FrenchReportRow Header, IReadOnlyList<FrenchReportRow> Rows, string EmptyText)
{
    public bool IsEmpty => Rows.Count == 0;
    public bool HasRows => Rows.Count > 0;
}

/// <summary>
/// The e-reporting window of a French business: every period of sales and payment data since the reform reached it,
/// what each holds, and whether the tax administration has it.
/// </summary>
public partial class FrenchEReportingModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;

    public FrenchEReportingModalViewModel() : this(() => App.CompanyManager?.CompanyData)
    {
    }

    public FrenchEReportingModalViewModel(Func<CompanyData?> data) => _data = data;

    internal static Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>Hands a finished period to the platform and records it; the screens tool puts a stand-in here.</summary>
    internal static Func<CompanyData, FrenchReportPeriod, Task<FrenchReportOutcome>> SendPeriod { get; set; } =
        (data, period) => FrenchPlatformActions.SendPeriodAsync(data, period);

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _calendarLine = string.Empty;

    public ObservableCollection<FrenchPeriodRow> SalesPeriods { get; } = [];
    public ObservableCollection<FrenchPeriodRow> PaymentPeriods { get; } = [];

    [ObservableProperty]
    private FrenchPeriodRow? _selected;

    [ObservableProperty]
    private string _periodTitle = string.Empty;

    [ObservableProperty]
    private string _periodLine = string.Empty;

    public ObservableCollection<FrenchReportTile> Tiles { get; } = [];
    public ObservableCollection<FrenchReportTable> Tables { get; } = [];

    [ObservableProperty]
    private string _stateTitle = string.Empty;

    [ObservableProperty]
    private string _stateText = string.Empty;

    [ObservableProperty]
    private bool _stateIsAccepted;

    [ObservableProperty]
    private bool _stateIsWaiting;

    [ObservableProperty]
    private bool _stateIsRejected;

    [ObservableProperty]
    private bool _stateIsOpen;

    [ObservableProperty]
    private bool _canSendNow;

    /// <summary>False under the débits option, where VAT on services is due on invoicing and no payment data goes out.</summary>
    [ObservableProperty]
    private bool _reportsPayments = true;

    [ObservableProperty]
    private string _sendNowText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendNowCommand))]
    private bool _isSending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSendProblem))]
    private string? _sendProblem;

    public bool HasSendProblem => !string.IsNullOrEmpty(SendProblem);

    public string LeftOutText => "Invoices between French businesses aren't in here: their e-invoices already carry the figures, and the Encaissée status carries the payments.".Translate();

    public void Open(FrenchReportKind kind = FrenchReportKind.Transactions, DateOnly? day = null)
    {
        if (_data() is not { } data || FranceModule.Settings(data) is not { } settings)
            return;
        var today = DateOnly.FromDateTime(Now());
        var platform = FrenchPlatforms.For(settings.Platform).Name;
        Subtitle = "{0} · {1} · through {2}".TranslateFormat(data.Settings.Company.Name, RegimeName(settings.VatRegime), platform);
        CalendarLine = settings.VatRegime switch
        {
            FrenchVatRegime.MonthlyReal => "Sales go every ten days and payments every month, as your monthly VAT return sets.".Translate(),
            FrenchVatRegime.QuarterlyReal => "Sales and payments go every month, as your quarterly VAT return sets.".Translate(),
            _ => "Sales and payments go every two months, as the franchise en base sets.".Translate()
        };
        var start = FrenchStatuses.SendingStart(settings.Size);
        Fill(SalesPeriods, data, settings, FrenchReportKind.Transactions, start, today);
        ReportsPayments = FrenchReports.ReportsPayments(settings);
        Fill(PaymentPeriods, data, settings, FrenchReportKind.Payments, start, ReportsPayments ? today : start.AddDays(-1));
        var list = kind == FrenchReportKind.Transactions || !ReportsPayments ? SalesPeriods : PaymentPeriods;
        Choose(day is { } d ? list.FirstOrDefault(p => p.Period.Contains(d)) ?? list.FirstOrDefault() : list.FirstOrDefault());
        IsOpen = true;
    }

    private static void Fill(ObservableCollection<FrenchPeriodRow> rows, CompanyData data, FranceEInvoiceSettings settings, FrenchReportKind kind,
        DateOnly start, DateOnly today)
    {
        rows.Clear();
        if (today < start)
            return;
        foreach (var period in FrenchReportCalendar.Between(settings.VatRegime, kind, start, today).Reverse())
        {
            var sent = settings.Reports.Where(r => r.Kind == kind && DateOnly.FromDateTime(r.From) == period.From).OrderBy(r => r.SentAt).LastOrDefault();
            var (state, chip) = sent switch
            {
                { State: FrenchReportState.Accepted } => ("Accepted".Translate(), FrenchPeriodChip.Accepted),
                { State: FrenchReportState.Rejected } => ("Rejected".Translate(), FrenchPeriodChip.Rejected),
                { State: FrenchReportState.Sent } => ("Sent".Translate(), FrenchPeriodChip.Waiting),
                _ when period.To >= today => ("Open".Translate(), FrenchPeriodChip.Open),
                _ when period.Opens > today => ("Not yet".Translate(), FrenchPeriodChip.Open),
                _ => ("Ready to send".Translate(), FrenchPeriodChip.Waiting)
            };
            var detail = sent == null
                ? "Due {0}".TranslateFormat(Short(period.Due))
                : "Sent {0}".TranslateFormat(Short(DateOnly.FromDateTime(Local(sent.SentAt))));
            rows.Add(new FrenchPeriodRow(period, Range(period), detail, state, chip, sent));
        }
    }

    [RelayCommand]
    private void Choose(FrenchPeriodRow? row)
    {
        if (row == null || _data() is not { } data || FranceModule.Settings(data) is not { } settings)
            return;
        foreach (var other in SalesPeriods.Concat(PaymentPeriods))
            other.IsSelected = other == row;
        Selected = row;
        SendProblem = null;
        var period = row.Period;
        var kind = period.Kind == FrenchReportKind.Transactions ? "Sales".Translate() : "Payments".Translate();
        PeriodTitle = "{0}, {1}".TranslateFormat(kind, Range(period, withYear: true));
        PeriodLine = period.Kind == FrenchReportKind.Transactions
            ? "Sales to households as totals for each day, and each invoice to a business outside France.".Translate()
            : "Money received for services whose VAT falls due on payment, from households and from businesses outside France.".Translate();
        Tiles.Clear();
        Tables.Clear();
        if (period.Kind == FrenchReportKind.Transactions)
            ShowTransactions(data, period);
        else
            ShowPayments(data, period);
        ShowState(row, settings);
    }

    private void ShowTransactions(CompanyData data, FrenchReportPeriod period)
    {
        var report = FrenchEReporting.Transactions(data, period);
        var domestic = DomesticCount(data, period);
        Tiles.Add(new FrenchReportTile(Money(report.Households.Sum(h => h.Net)), "Household sales before VAT".Translate(),
            Counted(report.Households.Sum(h => h.Count), "1 sale", "{0} sales")));
        Tiles.Add(new FrenchReportTile(Money(report.Households.Sum(h => h.Vat) + report.Foreign.Sum(f => f.Vat)), "VAT in this report".Translate(),
            "Households and foreign businesses".Translate()));
        Tiles.Add(new FrenchReportTile(Money(report.Foreign.Sum(f => f.Net)), "Foreign businesses before VAT".Translate(),
            Counted(report.Foreign.Count, "1 invoice", "{0} invoices")));
        Tiles.Add(new FrenchReportTile(domestic.ToString(CultureInfo.CurrentCulture), "E-invoices to French businesses".Translate(),
            "Went through the platforms, not reported here".Translate()));

        var households = report.Households.Select(h => new FrenchReportRow(Short(h.Day), CategoryName(h.Category), Rate(h.Rate),
            Money(h.Net), Money(h.Vat), h.Count.ToString(CultureInfo.CurrentCulture))).ToList();
        if (households.Count > 0)
            households.Add(new FrenchReportRow("Total".Translate(), string.Empty, string.Empty, Money(report.Households.Sum(h => h.Net)),
                Money(report.Households.Sum(h => h.Vat)), report.Households.Sum(h => h.Count).ToString(CultureInfo.CurrentCulture), true));
        Tables.Add(new FrenchReportTable("Sales to households".Translate(),
            "Summed for each day, category and VAT rate. No names or invoice numbers leave Argo.".Translate(),
            new FrenchReportRow("Day".Translate(), "Category".Translate(), "VAT rate".Translate(), "Before VAT".Translate(), "VAT".Translate(), "Sales".Translate()),
            households, "No sales to households in these days.".Translate()));

        var foreign = report.Foreign.Select(f => new FrenchReportRow(f.Number, ForeignName(f.Customer, f.CountryCode, f.VatId), Short(f.Date),
            Money(f.Net), Money(f.Vat), f.Category)).ToList();
        Tables.Add(new FrenchReportTable("Invoices to businesses outside France".Translate(),
            "Each one is reported with its number, the customer and the amounts.".Translate(),
            new FrenchReportRow("Invoice".Translate(), "Customer".Translate(), "Date".Translate(), "Before VAT".Translate(), "VAT".Translate(), "Category".Translate()),
            foreign, "No invoices to businesses outside France in these days.".Translate()));
    }

    private void ShowPayments(CompanyData data, FrenchReportPeriod period)
    {
        var report = FrenchEReporting.Payments(data, period);
        var all = report.Households.Concat(report.Foreign).ToList();
        Tiles.Add(new FrenchReportTile(Money(report.Households.Sum(p => p.Amount)), "Received from households".Translate(),
            Counted(report.Households.Sum(p => p.Count), "1 payment", "{0} payments")));
        Tiles.Add(new FrenchReportTile(Money(report.Foreign.Sum(p => p.Amount)), "Received from foreign businesses".Translate(),
            Counted(report.Foreign.Count, "1 payment", "{0} payments")));
        Tiles.Add(new FrenchReportTile(Money(all.Sum(p => VatIn(p.Amount, p.Rate))), "VAT that fell due".Translate(),
            "On the payments in this report".Translate()));
        Tiles.Add(new FrenchReportTile(CashedCount(data, period).ToString(CultureInfo.CurrentCulture), "Encaissées sent".Translate(),
            "For e-invoices to French businesses".Translate()));

        var households = report.Households.Select(p => new FrenchReportRow(Short(p.Day), "Services".Translate(), Rate(p.Rate),
            Money(p.Amount), Money(VatIn(p.Amount, p.Rate)), p.Count.ToString(CultureInfo.CurrentCulture))).ToList();
        if (households.Count > 0)
            households.Add(new FrenchReportRow("Total".Translate(), string.Empty, string.Empty, Money(report.Households.Sum(p => p.Amount)),
                Money(report.Households.Sum(p => VatIn(p.Amount, p.Rate))), report.Households.Sum(p => p.Count).ToString(CultureInfo.CurrentCulture), true));
        Tables.Add(new FrenchReportTable("Payments from households".Translate(),
            "Summed for each day and VAT rate, VAT included.".Translate(),
            new FrenchReportRow("Day".Translate(), "For".Translate(), "VAT rate".Translate(), "Received".Translate(), "Of which VAT".Translate(), "Payments".Translate()),
            households, "No payments from households in this period.".Translate()));

        var foreign = report.Foreign.Select(p => new FrenchReportRow(Short(p.Day), "{0} · {1}".TranslateFormat(p.InvoiceNumber ?? string.Empty, p.Customer ?? string.Empty),
            Rate(p.Rate), Money(p.Amount), Money(VatIn(p.Amount, p.Rate)), string.Empty)).ToList();
        Tables.Add(new FrenchReportTable("Payments from businesses outside France".Translate(),
            "Each one is reported against the invoice it pays.".Translate(),
            new FrenchReportRow("Received".Translate(), "Invoice".Translate(), "VAT rate".Translate(), "Amount".Translate(), "Of which VAT".Translate(), string.Empty),
            foreign, "No payments from businesses outside France in this period.".Translate()));
    }

    private void ShowState(FrenchPeriodRow row, FranceEInvoiceSettings settings)
    {
        var platform = FrenchPlatforms.For(settings.Platform).Name;
        var period = row.Period;
        StateIsAccepted = row.Chip == FrenchPeriodChip.Accepted;
        StateIsRejected = row.Chip == FrenchPeriodChip.Rejected;
        StateIsWaiting = row.Chip == FrenchPeriodChip.Waiting;
        StateIsOpen = row.Chip == FrenchPeriodChip.Open;
        var today = DateOnly.FromDateTime(Now());
        CanSendNow = period.To < today && period.Opens <= today && row.Submission is null or { State: FrenchReportState.Rejected };
        SendNowText = row.Submission is { State: FrenchReportState.Rejected } ? "Send again".Translate() : "Send now".Translate();
        (StateTitle, StateText) = row.Submission switch
        {
            { State: FrenchReportState.Accepted } s => ("The tax administration has it".Translate(),
                "Sent to {0} on {1} and acknowledged on {2}. Nothing more to do for these days.".TranslateFormat(platform, When(s.SentAt), When(s.AnsweredAt ?? s.SentAt))),
            { State: FrenchReportState.Rejected } s => ("The tax administration sent it back".Translate(),
                "{0} Fix it and send it again before {1}.".TranslateFormat(s.Rejection ?? string.Empty, Short(period.Due))),
            { State: FrenchReportState.Sent } s => ("Sent, waiting for the acknowledgement".Translate(),
                "{0} took it on {1} and passed it on. The tax administration usually answers within two days.".TranslateFormat(platform, When(s.SentAt))),
            _ when period.To >= today => ("Still open".Translate(), OpenText(period, settings.SendReportsAutomatically)),
            _ when period.Opens > today => ("Not open for sending yet".Translate(), settings.SendReportsAutomatically
                ? "It can go from {0}, when Argo sends it by itself. It is due by {1}.".TranslateFormat(Short(period.Opens), Short(period.Due))
                : "It can go from {0} and is due by {1}.".TranslateFormat(Short(period.Opens), Short(period.Due))),
            _ => ("Ready to send".Translate(), settings.SendReportsAutomatically
                ? "Argo sends it by itself today. It is due by {0}.".TranslateFormat(Short(period.Due))
                : "Send it by {0}.".TranslateFormat(Short(period.Due)))
        };
    }

    private static string OpenText(FrenchReportPeriod period, bool automatic)
    {
        var adding = period.Kind == FrenchReportKind.Transactions
            ? "Sales keep adding up until {0}.".TranslateFormat(Short(period.To))
            : "Payments keep adding up until {0}.".TranslateFormat(Short(period.To));
        return adding + " " + (automatic
            ? "Argo sends it by itself on {0}, and it is due by {1}.".TranslateFormat(Short(period.Opens), Short(period.Due))
            : "It is due by {0}.".TranslateFormat(Short(period.Due)));
    }

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendNow()
    {
        if (Selected is not { } row || !CanSendNow || _data() is not { } data || FranceModule.Settings(data) is null)
            return;
        SendProblem = null;
        IsSending = true;
        try
        {
            var outcome = await SendPeriod(data, row.Period);
            if (!outcome.Ok)
            {
                SendProblem = (outcome.Problem ?? FrenchPlatformMessages.Unreachable).Translate();
                return;
            }
            data.MarkAsModified();
            Open(row.Period.Kind, row.Period.From);
        }
        finally
        {
            IsSending = false;
        }
    }

    private bool CanSend() => !IsSending;

    [RelayCommand]
    private void Close() => IsOpen = false;

    // An invoice the platform rejected was never issued, so it isn't counted.
    private static int DomesticCount(CompanyData data, FrenchReportPeriod period) =>
        data.Invoices.Count(i => i.EInvoice?.France is { } track && !track.Has(FrenchStatuses.Rejected) && period.Contains(DateOnly.FromDateTime(i.IssueDate)));

    private static string Counted(int count, string one, string many) => count == 1 ? one.Translate() : many.TranslateFormat(count);

    private static int CashedCount(CompanyData data, FrenchReportPeriod period) =>
        data.Invoices.Sum(i => i.EInvoice?.France?.Events.Count(e => e.Code == FrenchStatuses.Cashed && period.Contains(DateOnly.FromDateTime(e.At))) ?? 0);

    private static decimal VatIn(decimal gross, decimal rate) =>
        rate == 0 ? 0 : Math.Round(gross - gross / (1 + rate / 100m), 2, MidpointRounding.AwayFromZero);

    private static string RegimeName(FrenchVatRegime regime) => regime switch
    {
        FrenchVatRegime.MonthlyReal => "réel normal, monthly".Translate(),
        FrenchVatRegime.QuarterlyReal => "réel normal, quarterly".Translate(),
        _ => "franchise en base".Translate()
    };

    private static string CategoryName(string code) => code switch
    {
        FrenchReportCategories.Goods => "Goods (TLB1)".Translate(),
        FrenchReportCategories.Services => "Services (TPS1)".Translate(),
        FrenchReportCategories.NotTaxable => "Not taxable in France (TNT1)".Translate(),
        _ => "Margin scheme (TMA1)".Translate()
    };

    private static string ForeignName(string customer, string country, string? vatId) =>
        string.IsNullOrEmpty(vatId) ? $"{customer} ({country})" : $"{customer} ({country}, {vatId})";

    private static string Money(decimal amount) => CurrencyInfo.FormatAmount(amount, "EUR");

    private static string Rate(decimal rate) => rate.ToString("0.##", CultureInfo.CurrentCulture) + " %";

    private static string Short(DateOnly day) => day.ToString("d MMM", CultureInfo.CurrentCulture);

    private static string When(DateTime at) => DateFormatService.Format(Local(at)) + " " + Local(at).ToString("t", CultureInfo.CurrentCulture);

    private static DateTime Local(DateTime at) => at.Kind == DateTimeKind.Utc ? at.ToLocalTime() : at;

    private static string Range(FrenchReportPeriod period, bool withYear = false)
    {
        var end = withYear ? period.To.ToString("d MMM yyyy", CultureInfo.CurrentCulture) : Short(period.To);
        return period.From.Month == period.To.Month
            ? $"{period.From.Day} – {end}"
            : $"{Short(period.From)} – {end}";
    }
}
