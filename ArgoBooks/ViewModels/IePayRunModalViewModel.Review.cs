using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

public partial class IePayRunModalViewModel
{
    /// <summary>The order the Worth knowing card lists the engine's notes in: tax first, then benefits, PRSI, pensions and pay, then what is due and when.</summary>
    private static readonly IeNoteKind[] NoteOrder =
    [
        IeNoteKind.EmergencyTax, IeNoteKind.RpnCeased, IeNoteKind.ClassSDirector, IeNoteKind.UnderSixteenClassM, IeNoteKind.CompanyCarNotionalPay,
        IeNoteKind.SmallBenefitTaxed, IeNoteKind.OwedBecomesBenefit, IeNoteKind.BenefitShortfall, IeNoteKind.NewLpt, IeNoteKind.TaxRefund,
        IeNoteKind.EmployerPrsiStep, IeNoteKind.PensionOverReliefLimit, IeNoteKind.MyFutureFundShortfall, IeNoteKind.NewEnrolment,
        IeNoteKind.BelowMinimumWage, IeNoteKind.SickPayOverFiveDays, IeNoteKind.SickPayBeforeThirteenWeeks, IeNoteKind.StaleRpn, IeNoteKind.StaleAepn,
        IeNoteKind.Week53, IeNoteKind.PrsiRateChange, IeNoteKind.MyFutureFundDeadline, IeNoteKind.SendByPayDate,
    ];

    #region Step 3: review

    public ObservableCollection<string> WorthKnowing { get; } = [];

    public bool HasWorthKnowing => WorthKnowing.Count > 0;

    public ObservableCollection<IePayRunBlock> Blocks { get; } = [];

    public bool HasBlocks => Blocks.Count > 0;

    /// <summary>Someone's RPN is older than the last import, so the review offers to go ahead on it when no import is possible today.</summary>
    [ObservableProperty]
    private bool _hasStaleRpn;

    public ObservableCollection<IePayRunReviewEmployee> ReviewEmployees { get; } = [];

    public ObservableCollection<IePayRunOwedRow> Owed { get; } = [];

    [ObservableProperty]
    private string _totalNet = string.Empty;

    [ObservableProperty]
    private string _netNote = string.Empty;

    [ObservableProperty]
    private string _totalCost = string.Empty;

    #endregion

    #region Step 2 to 3: the review

    private void ClearReview()
    {
        WorthKnowing.Clear();
        Blocks.Clear();
        ReviewEmployees.Clear();
        Owed.Clear();
        HasStaleRpn = false;
    }

    private void BuildReview()
    {
        ClearReview();
        if (_draft == null || Data is not { } data || TableFor(data, _frequency, _draft.PayDate) is not { } table)
            return;

        foreach (PayRunLine line in _draft.Lines)
            ReviewEmployees.Add(ReviewFor(data, line, table));
        if (ReviewEmployees.Count == 1)
            ReviewEmployees[0].IsExpanded = true;

        RefreshNotes();
        AddTotals(data, table);
    }

    /// <summary>Sorts the engine's notes into what blocks approving and what is worth knowing, an old RPN going to the second when no import is possible today.</summary>
    private void RefreshNotes()
    {
        WorthKnowing.Clear();
        Blocks.Clear();
        if (_draft == null || Data is not { } data || TableFor(data, _frequency, _draft.PayDate) is not { } table)
            return;

        List<IeNote> notes = [.. _payroll.Notes];
        HasStaleRpn = notes.Any(n => n.Kind == IeNoteKind.StaleRpn);
        bool Blocking(IeNote note) => note.Blocks && !(NoImportToday && note.Kind == IeNoteKind.StaleRpn);

        foreach (IeNote note in notes.Where(Blocking))
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == note.EmployeeId);
            string text = Worded(note, NameOf(data, note.EmployeeId), table, _frequency, _draft.PayDate);
            if (text.Length == 0 || Blocks.Any(b => b.Text == text))
                continue;
            Blocks.Add(note.Kind switch
            {
                IeNoteKind.NoEmployerNumber => new IePayRunBlock(text, "Payroll setup".Translate(), IePayrollWindows.OpenSetup),
                IeNoteKind.StaleRpn or IeNoteKind.RpnTaxYearMismatch => new IePayRunBlock(text, "Import RPNs".Translate(), IePayrollWindows.OpenRpns),
                IeNoteKind.BadPpsnCheckLetter or IeNoteKind.MissingEmploymentId or IeNoteKind.OvertimeWithoutRate when employee != null =>
                    new IePayRunBlock(text, "Edit employee".Translate(), () => IePayrollWindows.OpenEditEmployee(employee)),
                _ => new IePayRunBlock(text),
            });
        }

        // Naming someone in full only the first time keeps the card short and readable.
        var named = new HashSet<string>();
        foreach (IeNote note in notes.Where(n => !Blocking(n)).OrderBy(n => Array.IndexOf(NoteOrder, n.Kind) is var i and >= 0 ? i : NoteOrder.Length))
        {
            string name = NameOf(data, note.EmployeeId);
            if (note.EmployeeId.Length > 0 && !named.Add(note.EmployeeId))
                name = FirstName(name);
            string text = Worded(note, name, table, _frequency, _draft.PayDate);
            if (text.Length > 0 && !WorthKnowing.Contains(text))
                WorthKnowing.Add(text);
        }

        OnPropertyChanged(nameof(CanGoNext));
    }

    private string NameOf(CompanyData data, string employeeId) =>
        employeeId.Length == 0
            ? string.Empty
            : data.Employees.FirstOrDefault(e => e.Id == employeeId)?.Name ?? _draft?.Lines.FirstOrDefault(l => l.EmployeeId == employeeId)?.EmployeeName ?? string.Empty;

    /// <summary>One of the engine's notes in the user's language, with the figures it names.</summary>
    private string Worded(IeNote note, string name, IePayrollRateTable table, PayFrequency frequency, DateTime payDate)
    {
        string sentence = IeEngineNotes.Sentence(note, frequency, Today);
        if (sentence.Length == 0)
            return string.Empty;
        object[] values = IeEngineNotes.Arguments(note, name, table, frequency, payDate, CultureInfo.CurrentCulture);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, sentence.Translate(), values);
        }
        catch (FormatException)
        {
            // A translation that lost a placeholder falls back to the English sentence.
            return string.Format(CultureInfo.CurrentCulture, sentence, values);
        }
    }

    private IePayRunReviewEmployee ReviewFor(CompanyData data, PayRunLine line, IePayrollRateTable table)
    {
        IePayLine ie = line.Ie ?? new IePayLine();
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        bool emergency = ie.Basis == IeTaxBasis.Emergency;
        var lines = new List<IePayRunReviewLine>();

        foreach (IePayItemLine item in ie.Items.Where(i => i.Amount != 0m && !IePay.IsTaxFree(i)))
            lines.Add(new IePayRunReviewLine(ItemName(item, ie, employee), Amount(item.Amount)));
        lines.Add(new IePayRunReviewLine("Gross".Translate(), Amount(line.GrossPay), IsTotal: true));

        foreach (IePensionLine pension in ie.Pensions.Where(p => p.Employee != 0m))
            lines.Add(new IePayRunReviewLine(PensionName(pension, employee), Amount(-pension.Employee)));
        foreach (IeDeductionLine sacrifice in ie.Deductions.Where(d => d.Kind == IeOtherPayKind.SalarySacrifice && d.Amount != 0m))
            lines.Add(new IePayRunReviewLine(sacrifice.Name.Translate(), Amount(-sacrifice.Amount)));

        AddStatutory(lines, ie, IeStatutoryCodes.IncomeTax, emergency ? "Income tax (emergency)".Translate() : IePayrollEngine.IncomeTaxName.Translate());
        AddStatutory(lines, ie, IeStatutoryCodes.Usc, emergency ? "USC ({0}%)".TranslateFormat(Number(table.Usc.EmergencyPercent)) : IePayrollEngine.UscName);
        AddStatutory(lines, ie, IeStatutoryCodes.Prsi, IePayrollEngine.PrsiName);
        AddStatutory(lines, ie, IeStatutoryCodes.Lpt, IePayrollEngine.LptName.Translate());
        AddStatutory(lines, ie, IeStatutoryCodes.MyFutureFund, IePayrollEngine.MyFutureFundName);

        foreach (IeDeductionLine deduction in ie.Deductions.Where(d => d.Kind != IeOtherPayKind.SalarySacrifice && d.Amount != 0m))
            lines.Add(new IePayRunReviewLine(deduction.Name.Translate(), Amount(-deduction.Amount)));
        // Benefits are in the gross for tax but never paid, so the lines add up to the net pay.
        if (ie.NotionalPay != 0m)
            lines.Add(new IePayRunReviewLine("Benefits, not paid out".Translate(), Amount(-ie.NotionalPay)));
        foreach (IePayItemLine item in ie.Items.Where(i => i.Amount != 0m && IePay.IsTaxFree(i)))
            lines.Add(new IePayRunReviewLine("{0}, tax free".TranslateFormat(item.Name.Translate()), Amount(item.Amount)));
        if (ie.OwedByEmployee != 0m)
            lines.Add(new IePayRunReviewLine("Tax on benefits carried to a later pay".Translate(), Amount(ie.OwedByEmployee)));
        if (ie.Recovered != 0m)
            lines.Add(new IePayRunReviewLine("Owed from an earlier pay".Translate(), Amount(-ie.Recovered)));
        lines.Add(new IePayRunReviewLine("Net pay".Translate(), Amount(line.NetPay), IsNet: true));

        List<string> costs = [$"{IePayrollEngine.PrsiName} {Amount(ie.Prsi.Employer)}"];
        foreach (IePensionLine pension in ie.Pensions.Where(p => p.Employer != 0m))
            costs.Add($"{IePayrollEngine.PensionName(pension.Type).Translate()} {Amount(pension.Employer)}");
        if (ie.MyFutureFund is { Employer: not 0m } mff)
            costs.Add($"{IePayrollEngine.MyFutureFundName} {Amount(mff.Employer)}");

        return new IePayRunReviewEmployee
        {
            EmployeeId = line.EmployeeId,
            Name = line.EmployeeName,
            Gross = Amount(line.GrossPay),
            Net = "net {0}".TranslateFormat(Amount(line.NetPay)),
            Lines = lines,
            EmployerCost = "Your cost on top: {0}".TranslateFormat(string.Join(" · ", costs)),
            Basis = $"{TaxBasisText(ie)} · {PrsiText(ie.Prsi)}",
        };
    }

    private string ItemName(IePayItemLine item, IePayLine ie, Employee? employee)
    {
        switch (item.Kind)
        {
            case IePayItemKind.Salary when employee != null:
            {
                decimal days = ie.DaysPaid ?? DefaultDays(employee, IeSickPay.DaysOn(ie));
                return days == ie.WorkingDays ? "Salary".Translate() : "Salary, {0} of {1} days".TranslateFormat(Number(days), Number(ie.WorkingDays));
            }
            case IePayItemKind.Salary:
                return "Salary".Translate();
            case IePayItemKind.Hours when employee != null:
                return "{0} hours at {1}".TranslateFormat(Number(ie.Hours), Amount(IePay.RateOn(employee, RateDay(employee))));
            case IePayItemKind.Overtime:
                return "Overtime, {0} hours".TranslateFormat(Number(ie.OvertimeHours));
            case IePayItemKind.Benefit:
                return "{0} (notional)".TranslateFormat(item.Name.Translate());
            default:
                return item.Name.Translate();
        }
    }

    private static string PensionName(IePensionLine pension, Employee? employee)
    {
        string name = IePayrollEngine.PensionName(pension.Type).Translate();
        return employee?.Ie?.Pensions.FirstOrDefault(p => p.Id == pension.PensionId) is { EmployeeKind: IeAmountKind.Percent } own
            ? "{0} ({1}%)".TranslateFormat(name, Number(own.EmployeeAmount))
            : name;
    }

    private static void AddStatutory(List<IePayRunReviewLine> lines, IePayLine ie, string code, string name)
    {
        decimal amount = ie.Statutory.Where(s => s.Code == code).Sum(s => s.Employee);
        if (amount != 0m)
            lines.Add(new IePayRunReviewLine(name, Amount(-amount)));
    }

    private static string TaxBasisText(IePayLine ie)
    {
        string period = PeriodWord(ie.Frequency, ie.PeriodNumber);
        IeTaxWorking tax = ie.Tax;
        return ie.Basis switch
        {
            IeTaxBasis.Emergency when tax.PeriodCutOff > 0m => "Emergency, {0}: no credits, cut-off {1}".TranslateFormat(period, Amount(tax.PeriodCutOff)),
            IeTaxBasis.Emergency => "Emergency, {0}: no credits, all at the higher rate".TranslateFormat(period),
            IeTaxBasis.Week1 => "Week 1 basis, {0}: credits {1}, cut-off {2}".TranslateFormat(period, Amount(tax.PeriodCredits), Amount(tax.PeriodCutOff)),
            _ => "Cumulative, {0}: credits {1}, cut-off {2}".TranslateFormat(period, Amount(tax.CumulativeCredits), Amount(tax.CumulativeCutOff)),
        };
    }

    private static string PrsiText(IePrsiWorking prsi)
    {
        if (prsi.Exempt)
            return "PRSI exempt".Translate();
        List<string> weeks = [.. prsi.Weeks.Where(w => w.Weeks != 0).Select(w =>
            w.Weeks == 1 ? "{0}, 1 week".TranslateFormat(w.Subclass) : "{0}, {1} weeks".TranslateFormat(w.Subclass, w.Weeks))];
        return weeks.Count == 0 ? $"{IePayrollEngine.PrsiName} {prsi.Class}" : $"{IePayrollEngine.PrsiName} {string.Join("; ", weeks)}";
    }

    private void AddTotals(CompanyData data, IePayrollRateTable table)
    {
        PayRun run = _draft!;
        List<PayrollStatutoryLine> statutory = [.. run.Lines.SelectMany(l => l.Ie?.Statutory ?? [])];
        TotalNet = Euros(run.TotalNetPay);
        NetNote = "Paid to your employees on {0}".TranslateFormat(PayrollDateText.LongDate(run.PayDate));

        List<PayrollStatutoryLine> revenue = [.. statutory.Where(s => s.AgencyId == IeAgencies.Revenue)];
        if (revenue.Sum(s => s.Employee + s.Employer) is var toRevenue and not 0m)
            Owed.Add(new IePayRunOwedRow(IeAgencies.Revenue, "Owed to Revenue".Translate(), Euros(toRevenue), RevenueNote(data, revenue)));

        List<PayrollStatutoryLine> naersa = [.. statutory.Where(s => s.AgencyId == IeAgencies.Naersa)];
        if (naersa.Sum(s => s.Employee + s.Employer) is var toNaersa and not 0m)
        {
            DateTime due = IeEngineNotes.MyFutureFundDue(run.PayDate, table);
            Owed.Add(new IePayRunOwedRow(IeAgencies.Naersa, "Owed to NAERSA".Translate(), Euros(toNaersa),
                "Your employees' {0} and your {1}, by {2} on {3}".TranslateFormat(Amount(naersa.Sum(s => s.Employee)), Amount(naersa.Sum(s => s.Employer)),
                    due.ToString("HH:mm", CultureInfo.InvariantCulture), PayrollDateText.DayMonth(due))));
        }

        DateTime pensionDue = IePensions.DueBy(run.PayDate, table.Deadlines);
        foreach (IGrouping<string, PayrollStatutoryLine> pension in statutory.Where(s => IeAgencies.IsPension(s.AgencyId)).GroupBy(s => s.AgencyId))
        {
            decimal amount = pension.Sum(s => s.Employee + s.Employer);
            if (amount == 0m)
                continue;
            string employee = Amount(pension.Sum(s => s.Employee)), employer = Amount(pension.Sum(s => s.Employer));
            List<string> who = [.. run.Lines.Where(l => l.Ie?.Statutory.Any(s => s.AgencyId == pension.Key) == true).Select(l => FirstName(l.EmployeeName)).Distinct()];
            string by = PayrollDateText.DayMonth(pensionDue);
            Owed.Add(who.Count == 1
                ? new IePayRunOwedRow(pension.Key, "Owed to {0}'s {1}".TranslateFormat(who[0], pension.First().Name.Translate()), Euros(amount),
                    "{0}'s {1} and your {2}, by {3}".TranslateFormat(who[0], employee, employer, by))
                : new IePayRunOwedRow(pension.Key, "Owed to {0}".TranslateFormat(pension.First().AgencyName), Euros(amount),
                    "Your employees' {0} and your {1}, by {2}".TranslateFormat(employee, employer, by)));
        }

        TotalCost = Euros(run.TotalCost);
    }

    // PAYE, USC, PRSI and LPT go to Revenue together with the pay month's statement.
    private string RevenueNote(CompanyData data, List<PayrollStatutoryLine> revenue)
    {
        List<string> parts = [];
        void Part(string label, decimal amount)
        {
            if (amount != 0m)
                parts.Add($"{label} {Amount(amount)}");
        }

        Part("PAYE", revenue.Where(s => s.Code == IeStatutoryCodes.IncomeTax).Sum(s => s.Employee + s.Employer));
        Part(IePayrollEngine.UscName, revenue.Where(s => s.Code == IeStatutoryCodes.Usc).Sum(s => s.Employee + s.Employer));
        Part(IePayrollEngine.PrsiName, revenue.Where(s => s.Code == IeStatutoryCodes.Prsi).Sum(s => s.Employee + s.Employer));
        Part("LPT", revenue.Where(s => s.Code == IeStatutoryCodes.Lpt).Sum(s => s.Employee + s.Employer));

        DateTime month = MonthOf(_draft!.PayDate);
        IePayRevenue paying = SetupOf(data).PayRevenue;
        string by = PayrollDateText.DayMonth(RevenueDue(paying, month));
        string sentence = paying switch
        {
            IePayRevenue.VariableDirectDebit => "{0}, with {1}'s statement, collected by Direct Debit on {2}",
            IePayRevenue.Quarterly => "{0}, with {1}'s statement, paid for the quarter by {2}",
            _ => "{0}, with {1}'s statement, by {2} on ROS",
        };
        return sentence.TranslateFormat(string.Join(" · ", parts), PayrollDateText.MonthName(month), by);
    }

    /// <summary>When Revenue is paid for a pay month: the ROS payment day of the next month, Variable Direct Debit's collection day, or the ROS payment day after the quarter.</summary>
    private DateTime RevenueDue(IePayRevenue paying, DateTime month)
    {
        DateTime next = MonthOf(month).AddMonths(1);
        switch (paying)
        {
            case IePayRevenue.VariableDirectDebit:
            {
                IePayrollRateTable? rates = _rates.IsLoaded ? _rates.GetForDate(next) : null;
                int fromEnd = rates?.Deadlines.DirectDebitWorkingDayFromEnd is > 0 and var d ? d : 3;
                DateTime day = next.AddMonths(1).AddDays(-1);
                for (int found = 0; ; day = day.AddDays(-1))
                {
                    if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || rates?.IsPublicHoliday(day) == true)
                        continue;
                    if (++found == fromEnd)
                        return day;
                }
            }
            case IePayRevenue.Quarterly:
            {
                DateTime after = new DateTime(month.Year, (month.Month - 1) / 3 * 3 + 3, 1).AddMonths(1);
                return new DateTime(after.Year, after.Month, RosPaymentDay(after));
            }
            default:
                return new DateTime(next.Year, next.Month, RosPaymentDay(next));
        }
    }

    private int RosPaymentDay(DateTime month) =>
        (_rates.IsLoaded ? _rates.GetForDate(month) : null)?.Deadlines.RosPaymentDay is > 0 and var day ? Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)) : 23;

    /// <summary>Works the run out again once an employee, the setup, the RPNs or the AEPN change, since a PPSN or an employer number fixed there changes what blocks approving.</summary>
    public void EmployeeChanged()
    {
        if (!IsOpen)
            return;

        if (Step == 1 || _draft == null)
        {
            if (IsMissingPayDays)
                Start();
            else
                RefreshForPayDate();
            return;
        }

        ApplyHours();
        if (Step == 3)
            BuildReview();
        OnPropertyChanged(nameof(CanGoNext));
    }

    #endregion

    #region Approving

    private void Approve()
    {
        if (_draft == null || Data is not { } data)
            return;
        if (!_hasPayroll())
        {
            App.OpenPayrollUpgrade();
            return;
        }

        PayRun run = _draft;
        List<(Employee Employee, DateTime? EndDate, bool Archived)> before = Snapshot(data, run);
        data.PayRuns.Add(run);
        List<Expense> expenses = _payroll.ApproveAndRecord(data, run);
        List<(Employee Employee, DateTime? EndDate, bool Archived)> after = Snapshot(data, run);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunApproved, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.Ireland));
        App.CompanyManager?.MarkAsChanged();

        // Undo takes the wage expenses with the run, and gives a leaver whose final pay this was their place on the payroll back.
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Approve pay run {0}".TranslateFormat(run.Id),
            () =>
            {
                data.PayRuns.RemoveRecord(run);
                PayrollService.RemoveWageExpenses(data, expenses);
                Apply(before);
                App.CompanyManager?.MarkAsChanged();
                RaisePayRunChanged();
            },
            () =>
            {
                data.PayRuns.RestoreRecord(run);
                PayrollService.RestoreWageExpenses(data, expenses);
                Apply(after);
                App.CompanyManager?.MarkAsChanged();
                RaisePayRunChanged();
            }));

        _draft = null;
        IsOpen = false;
        RaisePayRunChanged();
    }

    private static List<(Employee Employee, DateTime? EndDate, bool Archived)> Snapshot(CompanyData data, PayRun run) =>
        [.. run.Lines.Select(l => data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId)).OfType<Employee>().Select(e => (e, e.EndDate, e.IsArchived))];

    private static void Apply(List<(Employee Employee, DateTime? EndDate, bool Archived)> state)
    {
        foreach ((Employee employee, DateTime? endDate, bool archived) in state)
        {
            employee.EndDate = endDate;
            employee.IsArchived = archived;
        }
    }

    #endregion

    #region Wording

    private static string CantWorkOut(IePayrollNotSupportedException ex) =>
        "Argo Books can't work out this pay run: {0}".TranslateFormat(ex.Message);

    /// <summary>The period as the notes name it: "January 2027 (month 1)", or "week 5, 23 January to 29 January 2027".</summary>
    private static string PeriodText(CompanyData data, PayFrequency frequency, DateTime payDate)
    {
        IePayPeriod period = IePeriods.For(frequency, payDate, SetupOf(data).PayDaysFor(frequency), DateTime.MinValue);
        string word = PeriodWord(frequency, period.PeriodNumber);
        if (frequency == PayFrequency.Monthly)
            return "{0} ({1})".TranslateFormat(PayrollDateText.MonthYear(payDate), word);
        (DateTime start, DateTime end) = IePayrollService.PeriodOf(data, frequency, payDate);
        return "{0}, {1} to {2}".TranslateFormat(word, PayrollDateText.DayFullMonth(start), PayrollDateText.LongDate(end));
    }

    private static string PeriodWord(PayFrequency frequency, int number) => (frequency switch
    {
        PayFrequency.Weekly => "week {0}",
        PayFrequency.Biweekly => "fortnight {0}",
        PayFrequency.FourWeekly => "period {0}",
        _ => "month {0}",
    }).TranslateFormat(number.ToString(CultureInfo.InvariantCulture));

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, Currency);

    private static string Euros(decimal amount) => MoneyFormat.Format(amount, Currency, "€", 2);

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static string IeDate(DateTime date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>"Monday 11 January".</summary>
    private static string DayWithMonth(DateTime date) => PayrollDateText.WithDay(date, PayrollDateText.DayFullMonth(date));

    private static string FirstName(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;

    private static DateTime MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    #endregion
}
