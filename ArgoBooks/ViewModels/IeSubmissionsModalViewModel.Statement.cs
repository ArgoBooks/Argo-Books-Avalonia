using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public partial class IeSubmissionsModalViewModel
{
    private DateTime? _month;

    /// <summary>The months of the year with a pay run, for the Month drop-down.</summary>
    public ObservableCollection<IeMonthOption> Months { get; } = [];

    [ObservableProperty]
    private IeMonthOption? _selectedMonth;

    [ObservableProperty]
    private string _statementFrom = string.Empty;

    public ObservableCollection<IeStatementRow> Statement { get; } = [];

    [ObservableProperty]
    private string _weeklyHeader = string.Empty;

    [ObservableProperty]
    private string _fortnightlyHeader = string.Empty;

    [ObservableProperty]
    private string _fourWeeklyHeader = string.Empty;

    [ObservableProperty]
    private string _monthlyHeader = string.Empty;

    [ObservableProperty]
    private bool _showsWeekly;

    [ObservableProperty]
    private bool _showsFortnightly;

    [ObservableProperty]
    private bool _showsFourWeekly;

    [ObservableProperty]
    private bool _showsMonthly;

    /// <summary>The month's files still to send or still without a response, which the statement leaves out.</summary>
    public ObservableCollection<string> StatementWaiting { get; } = [];

    public bool HasStatementWaiting => StatementWaiting.Count > 0;

    public ObservableCollection<IeStep> StatementSteps { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAcceptedLine))]
    private string _acceptedLine = string.Empty;

    public bool HasAcceptedLine => AcceptedLine.Length > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MarkAcceptedCommand))]
    private bool _canMarkAccepted;

    /// <summary>The payment cards for the month's Revenue and pension providers, shown by Record payment.</summary>
    [ObservableProperty]
    private bool _isPaymentsOpen;

    [ObservableProperty]
    private string _paymentsTitle = string.Empty;

    public ObservableCollection<IePaymentCard> Payments { get; } = [];

    public bool HasNoPayments => Payments.Count == 0;

    partial void OnSelectedMonthChanged(IeMonthOption? value)
    {
        if (_refreshing || value == null)
            return;
        _month = value.Month;
        IsPaymentsOpen = false;
        Refresh();
    }

    private void RefreshStatement(CompanyData data)
    {
        Statement.Clear();
        StatementWaiting.Clear();
        StatementSteps.Clear();
        Payments.Clear();
        AcceptedLine = string.Empty;
        CanMarkAccepted = false;
        ShowsWeekly = ShowsFortnightly = ShowsFourWeekly = ShowsMonthly = false;

        List<DateTime> months = [.. IeMonthlyStatement.Months(data, SelectedYear)];
        if (_month is { } wanted && wanted.Year == SelectedYear && !months.Contains(wanted))
            months = [.. months.Append(wanted).Order()];

        _refreshing = true;
        Same(Months, [.. months.Select(m => new IeMonthOption(m, PayrollDateText.MonthYear(m)))]);
        DateTime? chosen = _month is { } kept && months.Contains(kept) ? kept
            : months.Where(m => m <= Today).Select(m => (DateTime?)m).LastOrDefault() ?? months.Select(m => (DateTime?)m).FirstOrDefault();
        SelectedMonth = Months.FirstOrDefault(o => o.Month == chosen);
        _refreshing = false;

        if (chosen is not { } month)
        {
            StatementFrom = "No Irish pay runs in {0}.".TranslateFormat(SelectedYear);
            Notify();
            return;
        }

        if ((_services.RatesFor(month) ?? _services.RatesFor(month.AddMonths(1).AddDays(-1))) is not { } rates)
        {
            StatementFrom = "The Irish payroll rates for {0} aren't available yet.".TranslateFormat(PayrollDateText.MonthYear(month));
            Notify();
            return;
        }

        IeMonthlyStatementResult result = IeMonthlyStatement.For(data, month, rates);
        StatementFrom = IeMonthlyStatement.FromSubmissionsSentence.TranslateFormat(result.Submissions, PayrollDateText.MonthName(month));
        Columns(result);
        foreach (IeStatementWaiting waiting in result.Waiting)
        {
            string run = IeFilingText.ShortRun(waiting.Frequency, waiting.PeriodNumber, waiting.PayDate, waiting.RunSequence);
            StatementWaiting.Add((waiting.Kind == IeStatementWaitingKind.NotSent ? IeMonthlyStatement.SendFirstSentence : IeMonthlyStatement.ImportFirstSentence)
                .TranslateFormat(run));
        }

        StatementSteps.Add(new IeStep("1", IeMonthlyStatement.ReadySentence.TranslateFormat(IeFilingText.DayDate(result.ReadyBy))));
        StatementSteps.Add(new IeStep("2", IeMonthlyStatement.AcceptSentence.TranslateFormat(IeFilingText.DayDate(result.ReturnOn))));
        string pay = result.PayRevenue switch
        {
            IePayRevenue.VariableDirectDebit => IeMonthlyStatement.PayDirectDebitSentence,
            IePayRevenue.Quarterly => IeMonthlyStatement.PayQuarterlySentence,
            _ => IeMonthlyStatement.PayRosSentence,
        };
        StatementSteps.Add(new IeStep("3", pay.TranslateFormat(IeEmployeeText.Amount(result.ToPay), IeFilingText.DayDate(result.PayBy))));

        if (result.AcceptedOn is { } accepted)
            AcceptedLine = IeMonthlyStatement.AcceptedSentence.TranslateFormat(IeEmployeeText.CardDate(accepted));
        CanMarkAccepted = result.AcceptedOn == null && result.Submissions > 0;

        PaymentsTitle = "Payments for {0}".TranslateFormat(PayrollDateText.MonthYear(month));
        foreach (IeDue due in IeRemittances.Dues(data, month.Year, _services.Rates).Where(d => d.Payee != IePayee.Naersa && d.PeriodStart <= month && month <= d.PeriodEnd))
            Payments.Add(_cards.Card(due));

        Notify();
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(HasStatementWaiting));
        OnPropertyChanged(nameof(HasNoPayments));
    }

    /// <summary>A column for each frequency paid in the month, then the total, with a row for each tax.</summary>
    private void Columns(IeMonthlyStatementResult result)
    {
        IeStatementColumn? Of(PayFrequency frequency) => result.Columns.FirstOrDefault(c => c.Frequency == frequency);
        IeStatementColumn? weekly = Of(PayFrequency.Weekly);
        IeStatementColumn? fortnightly = Of(PayFrequency.Biweekly);
        IeStatementColumn? fourWeekly = Of(PayFrequency.FourWeekly);
        IeStatementColumn? monthly = Of(PayFrequency.Monthly);

        ShowsWeekly = weekly != null;
        ShowsFortnightly = fortnightly != null;
        ShowsFourWeekly = fourWeekly != null;
        ShowsMonthly = monthly != null;
        WeeklyHeader = (weekly?.Runs > 1 ? "Weekly runs" : "Weekly run").Translate();
        FortnightlyHeader = (fortnightly?.Runs > 1 ? "Fortnightly runs" : "Fortnightly run").Translate();
        FourWeeklyHeader = (fourWeekly?.Runs > 1 ? "Four-weekly runs" : "Four-weekly run").Translate();
        MonthlyHeader = (monthly?.Runs > 1 ? "Monthly runs" : "Monthly run").Translate();

        IeStatementRow Line(string name, Func<IeStatementColumn, decimal> amount, decimal total, bool isTotal = false)
        {
            string Cell(IeStatementColumn? column) => column == null ? string.Empty : IeEmployeeText.Amount(amount(column));
            return new IeStatementRow(name, Cell(weekly), Cell(fortnightly), Cell(fourWeekly), Cell(monthly), IeEmployeeText.Amount(total), isTotal)
            {
                ShowsWeekly = ShowsWeekly,
                ShowsFortnightly = ShowsFortnightly,
                ShowsFourWeekly = ShowsFourWeekly,
                ShowsMonthly = ShowsMonthly,
            };
        }

        Statement.Add(Line("Income tax".Translate(), c => c.Tax, result.Tax));
        Statement.Add(Line("USC".Translate(), c => c.Usc, result.Usc));
        Statement.Add(Line("PRSI".Translate(), c => c.Prsi, result.Prsi));
        Statement.Add(Line("LPT".Translate(), c => c.Lpt, result.Lpt));
        Statement.Add(Line("Total".Translate(), c => c.Total, result.Total, isTotal: true));
    }

    [RelayCommand(CanExecute = nameof(CanMarkAccepted))]
    private void MarkAccepted()
    {
        if (!_services.Allowed() || Data is not { } data || SelectedMonth is not { } month)
            return;
        ClearMessages();
        Record("Mark statement accepted".Translate(), [IeMonthlyStatement.MarkAccepted(data, month.Month, Today)]);
    }

    /// <summary>Shows the payment cards under the statement.</summary>
    [RelayCommand]
    private void RecordPayment()
    {
        if (_services.Allowed())
            IsPaymentsOpen = true;
    }
}
