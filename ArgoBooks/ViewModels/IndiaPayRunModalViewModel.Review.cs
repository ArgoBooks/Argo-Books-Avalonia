using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.ViewModels;

public partial class IndiaPayRunModalViewModel
{
    #region Step 2 to 3: the review

    private void ClearReview()
    {
        WorthKnowing.Clear();
        Blocks.Clear();
        ReviewEmployees.Clear();
    }

    private void BuildReview()
    {
        ClearReview();
        if (_draft == null || Data is not { } data || Table is not { } table)
            return;

        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        List<(PayRunLine Line, Employee? Employee)> lines = [.. _draft.Lines.Select(l => (l, data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId)))];
        foreach ((PayRunLine line, _) in lines)
        {
            ReviewEmployees.Add(ReviewFor(line));
        }

        AddAttendanceNotes(lines);
        AddWelfareFundNotes(lines, table, setup);
        AddMinimumWageNote(lines, setup);
        AddOverlapNotes(data);
        AddUncheckedNotes(data, lines, table, setup);
        AddBlocks(lines);

        List<IndiaStatutoryLine> statutory = [.. _draft.Lines.SelectMany(l => l.India?.Statutory ?? [])];
        decimal employee = statutory.Sum(s => s.Employee);
        decimal employer = statutory.Sum(s => s.Employer);
        decimal admin = statutory.Where(s => s.Code == IndiaStatutoryCodes.PfAdmin).Sum(s => s.Employer);
        TotalNet = RupeesExact(_draft.Lines.Sum(l => l.NetPay));
        NetNote = "Paid to your employees on {0}".TranslateFormat(IndiaPayText.LongDate(_draft.PayDate));
        Owed = RupeesExact(employee + employer);
        OwedNote = DuesNote(IndiaPayrollDues.For(data, _draft, table));
        TakenFromPay = IndiaPayText.Amount(employee);
        EmployerShare = IndiaPayText.Amount(employer);
        PfAdminNote = admin > 0m
            ? "PF admin {0} ({1}, at least {2}) is worked out on the whole run.".TranslateFormat(
                RupeesExact(admin), IndiaPayText.Percent(table.ProvidentFund.AdminRate), IndiaPayText.Rupees(table.ProvidentFund.AdminMinimum))
            : string.Empty;
        TotalCost = RupeesExact(_draft.TotalGross + employer);
    }

    private static IndiaPayRunReviewEmployee ReviewFor(PayRunLine line)
    {
        IndiaPayLine india = line.India ?? new IndiaPayLine();
        var lines = new List<IndiaPayRunReviewLine>();
        foreach (IndiaEarning earning in india.Earnings.Where(e => e.Amount != 0m))
        {
            string name = earning.PaidAs == IndiaComponentPaidAs.OvertimeHours
                ? "Overtime, {0} hours".TranslateFormat(Number(india.OvertimeHours))
                : earning.Name.Translate();
            lines.Add(new IndiaPayRunReviewLine(name, IndiaPayText.Amount(earning.Amount)));
        }

        lines.Add(new IndiaPayRunReviewLine("Gross".Translate(), IndiaPayText.Amount(line.GrossPay), IsTotal: true));
        foreach (IGrouping<string, IndiaStatutoryLine> deduction in india.Statutory
                     .Where(s => s.Employee != 0m)
                     .OrderBy(s => DeductionOrder(s.Code))
                     .GroupBy(s => s.Code == IndiaStatutoryCodes.ProvidentFund ? "PF" : s.Name))
        {
            lines.Add(new IndiaPayRunReviewLine(deduction.Key.Translate(), IndiaPayText.Amount(-deduction.Sum(s => s.Employee))));
        }

        lines.Add(new IndiaPayRunReviewLine("Net pay".Translate(), IndiaPayText.Amount(line.NetPay), IsNet: true));

        List<IndiaEmployerCost> costs = IndiaPayslips.EmployerCosts(line);
        return new IndiaPayRunReviewEmployee
        {
            Name = line.EmployeeName,
            Gross = IndiaPayText.Amount(line.GrossPay),
            Net = "net {0}".TranslateFormat(IndiaPayText.Amount(line.NetPay)),
            Lines = lines,
            EmployerCost = costs.Count == 0
                ? string.Empty
                : "Your cost on top: {0}".TranslateFormat(string.Join(" · ", costs.Select(c => $"{c.Name.Translate()} {IndiaPayText.Amount(c.Amount)}"))),
            CodeWages = india.CodeWages > 0m && line.GrossPay > 0m
                ? "Code wages {0} (left-out items {1} of pay)".TranslateFormat(IndiaPayText.Amount(india.CodeWages), IndiaPayText.WholePercent(india.LeftOut / line.GrossPay))
                : string.Empty,
        };
    }

    private void AddAttendanceNotes(List<(PayRunLine Line, Employee? Employee)> lines)
    {
        foreach ((PayRunLine line, Employee? employee) in lines)
        {
            if (line.India is not { } india)
                continue;

            if (india.OvertimeHours > 0m)
            {
                decimal overtime = india.Earnings.Where(e => e.PaidAs == IndiaComponentPaidAs.OvertimeHours).Sum(e => e.Amount);
                string text = employee?.India?.Gender switch
                {
                    IndiaGender.Female => "{0}: {1} overtime hours at twice her normal rate, {2}.".Translate(),
                    IndiaGender.Male => "{0}: {1} overtime hours at twice his normal rate, {2}.".Translate(),
                    _ => "{0}: {1} overtime hours at twice their normal rate, {2}.".Translate(),
                };
                WorthKnowing.Add(string.Format(text, line.EmployeeName, Number(india.OvertimeHours), IndiaPayText.Rupees(overtime)));
            }

            // Someone who joined or left inside the month has days unpaid for that too, so only a whole month's employee is told what the days cost.
            if (india.DaysWithoutPay > 0m && india.DaysPaid + india.DaysWithoutPay == india.DaysInMonth)
            {
                decimal less = india.Earnings.Where(e => e.PaidAs == IndiaComponentPaidAs.Monthly).Sum(e => e.MonthlyRate - e.Amount);
                WorthKnowing.Add(india.DaysWithoutPay == 1m
                    ? "{0}: 1 day without pay, {1} less.".TranslateFormat(line.EmployeeName, IndiaPayText.Rupees(less))
                    : "{0}: {1} days without pay, {2} less.".TranslateFormat(line.EmployeeName, Number(india.DaysWithoutPay), IndiaPayText.Rupees(less)));
            }
        }
    }

    private void AddWelfareFundNotes(List<(PayRunLine Line, Employee? Employee)> lines, IndiaPayrollRateTable table, IndiaPayrollSetup setup)
    {
        DateTime wageEnd = MonthOf(_draft!.PeriodEnd).AddMonths(1).AddDays(-1);
        List<IGrouping<string, (PayRunLine Line, IndiaStatutoryLine Fund)>> funds = [.. lines
            .SelectMany(p => (p.Line.India?.Statutory ?? []).Where(IsWelfareFund).Select(s => (p.Line, Fund: s)))
            .GroupBy(p => p.Fund.AgencyId, StringComparer.OrdinalIgnoreCase)];

        foreach (IGrouping<string, (PayRunLine Line, IndiaStatutoryLine Fund)> fund in funds)
        {
            IndiaStatutoryLine first = fund.First().Fund;
            string state = first.Code[IndiaStatutoryCodes.LabourWelfareFundPrefix.Length..];
            int slash = fund.Key.IndexOf('/');
            IndiaLabourWelfareFundRates? rates = table.LabourWelfareFundFor(state, wageEnd, slash >= 0 ? fund.Key[(slash + 1)..] : setup.StateLevies.WelfareFunds.GetValueOrDefault(state));
            string name = funds.Count > 1 ? first.AgencyName : first.Name.Translate();

            List<decimal> taken = [.. fund.Select(p => p.Fund.Employee - p.Fund.CatchUpEmployee).Where(a => a > 0m)];
            if (rates is { DeductionMonths.Count: > 0 and < 12 } && taken.Count > 0)
            {
                string months = IndiaPayText.List([.. rates.DeductionMonths.Order().Select(IndiaPayText.MonthName)]);
                WorthKnowing.Add(taken.Distinct().Count() == 1
                    ? taken.Count == 1
                        ? "{0} comes from {1} pay: {2} from 1 employee.".TranslateFormat(name, months, IndiaPayText.Rupees(taken[0]))
                        : "{0} comes from {1} pay: {2} from {3} employees.".TranslateFormat(name, months, IndiaPayText.Rupees(taken[0]), taken.Count)
                    : "{0} comes from {1} pay.".TranslateFormat(name, months));
            }

            decimal catchUpEmployee = fund.Sum(p => p.Fund.CatchUpEmployee);
            decimal catchUpEmployer = fund.Sum(p => p.Fund.CatchUpEmployer);
            if (catchUpEmployee + catchUpEmployer > 0m)
            {
                WorthKnowing.Add("{0} went up earlier in the year, so this run catches up {1} from pay and {2} from you for the months before.".TranslateFormat(
                    name, IndiaPayText.Rupees(catchUpEmployee), IndiaPayText.Rupees(catchUpEmployer)));
            }

            decimal topUp = fund.Sum(p => p.Fund.TopUp);
            if (topUp > 0m && rates?.EmployerMinimum is { } minimum)
            {
                WorthKnowing.Add("{0}: your share is topped up by {1} to the {2} the fund asks of every business.".TranslateFormat(
                    name, IndiaPayText.Rupees(topUp), IndiaPayText.Rupees(minimum)));
            }

            // Managers are left out of the fund by law, which is easy to mistake for a missing deduction.
            foreach ((PayRunLine line, Employee? employee) in lines.Where(p => p.Employee?.India?.StateLevies.Role == IndiaLwfRole.Manager
                                                                                && IndiaStateLevyRun.StateOf(string.IsNullOrWhiteSpace(p.Line.Province) ? p.Employee!.Province : p.Line.Province) == state
                                                                                && !(p.Line.India?.Statutory.Any(IsWelfareFund) ?? false)))
            {
                WorthKnowing.Add(employee?.India?.Gender switch
                {
                    IndiaGender.Female => "{0} is a manager, so the Labour Welfare Fund doesn't cover her.".TranslateFormat(line.EmployeeName),
                    IndiaGender.Male => "{0} is a manager, so the Labour Welfare Fund doesn't cover him.".TranslateFormat(line.EmployeeName),
                    _ => "{0} is a manager, so the Labour Welfare Fund doesn't cover them.".TranslateFormat(line.EmployeeName),
                });
            }
        }
    }

    private void AddMinimumWageNote(List<(PayRunLine Line, Employee? Employee)> lines, IndiaPayrollSetup setup)
    {
        if (setup.MinimumWage is not { } minimum || minimum <= 0m)
            return;

        List<PayRunLine> under = [.. lines.Select(p => p.Line).Where(l => l.India is { } india && MonthlyPay(india) is var monthly and > 0m && monthly < minimum)];
        foreach (PayRunLine line in under)
        {
            WorthKnowing.Add("{0} is paid {1}, under the {2} minimum wage you entered.".TranslateFormat(
                line.EmployeeName, IndiaPayText.Rupees(MonthlyPay(line.India!)), IndiaPayText.Rupees(minimum)));
        }

        if (under.Count == 0)
            WorthKnowing.Add("Everyone is paid at least the {0} minimum wage.".TranslateFormat(IndiaPayText.Rupees(minimum)));
    }

    private void AddOverlapNotes(CompanyData data)
    {
        var paying = _draft!.Lines.Select(l => l.EmployeeId).ToHashSet(StringComparer.Ordinal);
        foreach (PayRun run in data.PayRuns.Where(r => r.Id != _draft.Id && r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 }
                                                       && r.PeriodStart.Date <= _draft.PeriodEnd.Date && r.PeriodEnd.Date >= _draft.PeriodStart.Date
                                                       && r.Lines.Any(l => paying.Contains(l.EmployeeId))))
        {
            WorthKnowing.Add("{0} already paid {1} to {2}, which overlaps this period. Continue only if this run is meant to be on top of it.".TranslateFormat(
                run.Id, run.PeriodStart.ToString("d MMM", CultureInfo.InvariantCulture), run.PeriodEnd.ToString("d MMM yyyy", CultureInfo.InvariantCulture)));
        }
    }

    // Each state levy, central figure and tax figure the run used that nobody has read on an official page, so the owner checks it before paying.
    private void AddUncheckedNotes(CompanyData data, List<(PayRunLine Line, Employee? Employee)> lines, IndiaPayrollRateTable table, IndiaPayrollSetup setup)
    {
        DateTime wageEnd = MonthOf(_draft!.PeriodEnd).AddMonths(1).AddDays(-1);
        Dictionary<string, int> staff = IndiaStateLevyRun.StaffByState(data, _draft.PeriodEnd);
        var levies = new Dictionary<string, List<IndiaUncheckedPart>>(StringComparer.Ordinal);
        foreach ((PayRunLine line, Employee? employee) in lines)
        {
            if (employee == null)
                continue;

            string state = IndiaStateLevyRun.StateOf(string.IsNullOrWhiteSpace(line.Province) ? employee.Province : line.Province);
            var input = new IndiaPayInput(employee, line, _draft.PayDate, _draft.PeriodStart, _draft.PeriodEnd, table, []) { Setup = setup, StaffByState = staff };
            IndiaStateLevyContext context = IndiaStateLevies.ContextFor(input, null);
            foreach (IndiaUncheckedLevy levy in IndiaStateLevies.Unchecked(table, state, wageEnd, employee, context))
            {
                bool off = levy.Rates is IndiaProfessionalTaxRates
                    ? context.ProfessionalTaxOff.Contains(state, StringComparer.OrdinalIgnoreCase)
                    : context.WelfareFundOff.Contains(state, StringComparer.OrdinalIgnoreCase)
                      || (levy.Rates is IndiaLabourWelfareFundRates lwf && !IndiaStateLevies.Covered(lwf, state, context));
                if (off)
                    continue;

                string agency = levy.Rates.AgencyNameOrDefault();
                List<IndiaUncheckedPart> parts = levies.TryGetValue(agency, out List<IndiaUncheckedPart>? known) ? known : levies[agency] = [];
                parts.AddRange(levy.Parts.Where(p => !parts.Contains(p)));
            }
        }

        foreach ((string agency, List<IndiaUncheckedPart> parts) in levies)
        {
            WorthKnowing.Add("{0}: Argo Books hasn't checked {1} on an official page yet. Confirm before you pay.".TranslateFormat(
                agency, IndiaPayText.List([.. parts.Order().Select(PartName)])));
        }

        List<IndiaStatutoryLine> statutory = [.. _draft.Lines.SelectMany(l => l.India?.Statutory ?? [])];
        IEnumerable<IndiaCentralSource> central = [];
        if (statutory.Any(s => IndiaStatutoryCodes.AgencyFor(s.Code) == IndiaStatutoryCodes.Epfo))
            central = central.Concat(table.ProvidentFund.Sources);
        if (statutory.Any(s => s.Code == IndiaStatutoryCodes.Esi))
            central = central.Concat(table.Esi.Sources);
        if (_draft.Lines.Any(l => l.India is { OvertimeHours: > 0m }))
            central = central.Concat(table.Wages.Sources);
        foreach (IndiaCentralSource source in central.Where(s => !s.Checked))
        {
            WorthKnowing.Add("Argo Books hasn't checked this on an official page yet: {0}. Confirm it before you pay.".TranslateFormat(source.Covers.Translate().TrimEnd('.')));
        }

        List<string> tax = [.. _draft.Lines.SelectMany(l => l.India?.IncomeTax?.Unchecked ?? []).Distinct(StringComparer.Ordinal)];
        if (tax.Count > 0)
        {
            WorthKnowing.Add("Income tax: Argo Books hasn't checked {0} on an official page yet. Confirm before you pay.".TranslateFormat(
                IndiaPayText.List([.. tax.Select(TaxFigureName)])));
        }
    }

    private void AddBlocks(List<(PayRunLine Line, Employee? Employee)> lines)
    {
        foreach ((PayRunLine line, Employee? employee) in lines)
        {
            if (employee?.India is not { } details || line.India is not { } india)
                continue;

            string first = line.EmployeeName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? line.EmployeeName;
            if (india.IncomeTax is { NoPan: true } && india.Statutory.Any(s => s.Code == IndiaStatutoryCodes.Tds && s.Employee > 0m))
            {
                string rate = IndiaPayText.WholePercent(Table?.IncomeTax.NoPanRate ?? 0.2m);
                Blocks.Add(new IndiaPayRunBlock("Add {0}'s PAN, or tax will be taken at {1}.".TranslateFormat(first, rate),
                    "Add PAN".Translate(), () => IndiaPayrollWindows.OpenEditEmployee(employee), "Take {0}".TranslateFormat(rate), RefreshCanGoNext));
            }

            if (details.PfMember && string.IsNullOrWhiteSpace(details.Uan) && india.Statutory.Any(s => s.Code == IndiaStatutoryCodes.ProvidentFund))
            {
                Blocks.Add(new IndiaPayRunBlock("Add {0}'s UAN before approving: the PF return needs one for everyone in PF.".TranslateFormat(first),
                    "Add UAN".Translate(), () => IndiaPayrollWindows.OpenEditEmployee(employee), null, RefreshCanGoNext));
            }
        }
    }

    private void RefreshCanGoNext() => OnPropertyChanged(nameof(CanGoNext));

    /// <summary>Works the run out again once an employee is saved, since a PAN or UAN added there changes the tax and what blocks approving.</summary>
    public void EmployeeChanged()
    {
        if (!IsOpen || _draft == null || Step < 2)
            return;

        ApplyAttendance();
        if (Step == 3)
            BuildReview();
    }

    #endregion

    #region Approving

    private void Approve()
    {
        if (_draft == null || Data is not { } data)
            return;

        PayRun run = _draft;
        data.PayRuns.Add(run);
        List<Expense> expenses = _payroll.ApproveAndRecord(data, run);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunApproved, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.India));
        App.CompanyManager?.MarkAsChanged();

        // Undo takes the wage expenses with the run, or the wages would stay in the books without it.
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Approve pay run {0}".TranslateFormat(run.Id),
            () =>
            {
                data.PayRuns.RemoveRecord(run);
                Core.Services.PayrollService.RemoveWageExpenses(data, expenses);
                App.CompanyManager?.MarkAsChanged();
                PayRunChanged?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                data.PayRuns.RestoreRecord(run);
                Core.Services.PayrollService.RestoreWageExpenses(data, expenses);
                App.CompanyManager?.MarkAsChanged();
                PayRunChanged?.Invoke(this, EventArgs.Empty);
            }));

        _draft = null;
        IsOpen = false;
        PayRunChanged?.Invoke(this, EventArgs.Empty);
    }

    #endregion

    #region Wording

    /// <summary>When each body is owed the run's amounts, such as "PF and ESI by 15 Jan, TDS by 7 Jan", with bodies due the same day named together.</summary>
    public static string DuesNote(IEnumerable<IndiaRunDue> dues)
    {
        List<IndiaRunDue> owed = [.. dues.Where(d => d.Amount > 0m).OrderBy(d => KindOrder(d.Code)).ThenBy(d => d.AgencyId, StringComparer.Ordinal)];
        List<(string Label, DateTime? Due)> labels = [.. owed.Select(d => (DueLabel(d, owed.Count(o => KindOrder(o.Code) == KindOrder(d.Code)) > 1, shortNames: false), d.Due))];
        return string.Join(", ", Grouped(labels));
    }

    /// <summary>The bodies due on the earliest day, such as "PF and ESI by 15 Jan", in the short names the Pay Runs cards use.</summary>
    public static string DueNextNote(IReadOnlyList<IndiaRunDue> dues, DateTime due)
    {
        List<IndiaRunDue> owed = [.. dues.Where(d => d.Due == due).OrderBy(d => KindOrder(d.Code))];
        List<string> names = [.. owed.Select(d => DueLabel(d, owed.Count(o => KindOrder(o.Code) == KindOrder(d.Code)) > 1, shortNames: true)).Distinct()];
        return "{0} by {1}".TranslateFormat(IndiaPayText.List(names), due.ToString("d MMM", CultureInfo.InvariantCulture));
    }

    /// <summary>The short names of the bodies owed, such as "PF, ESI, PT", in the order the review lists them.</summary>
    public static string OwedTo(IEnumerable<string> codes) =>
        string.Join(", ", codes.Distinct().OrderBy(KindOrder).Select(c => ShortName(c).Translate()).Distinct());

    private static IEnumerable<string> Grouped(List<(string Label, DateTime? Due)> labels)
    {
        for (int i = 0; i < labels.Count;)
        {
            int j = i;
            var names = new List<string>();
            while (j < labels.Count && labels[j].Due == labels[i].Due)
            {
                if (!names.Contains(labels[j].Label))
                    names.Add(labels[j].Label);
                j++;
            }

            yield return labels[i].Due is { } due
                ? "{0} by {1}".TranslateFormat(IndiaPayText.List(names), due.ToString("d MMM", CultureInfo.InvariantCulture))
                : IndiaPayText.List(names);
            i = j;
        }
    }

    private static string DueLabel(IndiaRunDue due, bool sameKindTwice, bool shortNames)
    {
        string name = shortNames ? ShortName(due.Code).Translate() : LongName(due.Code).Translate();
        int colon = due.Code.IndexOf(':');
        return sameKindTwice && colon >= 0 ? $"{name} ({due.Code[(colon + 1)..]})" : name;
    }

    private static int KindOrder(string code) => code switch
    {
        IndiaStatutoryCodes.ProvidentFund or IndiaStatutoryCodes.Pension or IndiaStatutoryCodes.Edli or IndiaStatutoryCodes.PfAdmin => 0,
        IndiaStatutoryCodes.Esi => 1,
        IndiaStatutoryCodes.Tds => 2,
        _ when code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) => 3,
        _ when code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal) => 4,
        _ => 5,
    };

    private static string ShortName(string code) => KindOrder(code) switch
    {
        0 => "PF",
        1 => "ESI",
        2 => "TDS",
        3 => "LWF",
        4 => "PT",
        _ => code,
    };

    private static string LongName(string code) => KindOrder(code) == 4 ? "Professional Tax" : ShortName(code);

    private static int DeductionOrder(string code) => code switch
    {
        IndiaStatutoryCodes.ProvidentFund => 0,
        IndiaStatutoryCodes.Esi => 1,
        _ when code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal) => 2,
        _ when code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) => 3,
        IndiaStatutoryCodes.Tds => 5,
        _ => 4,
    };

    private static string PartName(IndiaUncheckedPart part) => part switch
    {
        IndiaUncheckedPart.Figures => "the amounts".Translate(),
        IndiaUncheckedPart.LocalBody => "the local body's amounts".Translate(),
        IndiaUncheckedPart.Due => "the due date".Translate(),
        IndiaUncheckedPart.DeductionMonths => "the months it is taken in".Translate(),
        IndiaUncheckedPart.IncomeTest => "who has to pay".Translate(),
        IndiaUncheckedPart.LumpSum => "the yearly lump sum".Translate(),
        IndiaUncheckedPart.ExemptionReason => "the exemption".Translate(),
        IndiaUncheckedPart.BusinessOwnTax => "the business's own tax".Translate(),
        _ => "a change waiting for its start date".Translate(),
    };

    private static string TaxFigureName(string figure) => figure switch
    {
        IndiaIncomeTaxFigures.NewRegime => "the new regime's slabs".Translate(),
        IndiaIncomeTaxFigures.OldRegime => "the old regime's slabs".Translate(),
        IndiaIncomeTaxFigures.Cess => "the cess".Translate(),
        IndiaIncomeTaxFigures.NoPan => "the rate without a PAN".Translate(),
        IndiaIncomeTaxFigures.Rounding => "the rounding".Translate(),
        IndiaIncomeTaxFigures.Hra => "the house rent exemption".Translate(),
        IndiaIncomeTaxFigures.Savings => "the savings deduction".Translate(),
        IndiaIncomeTaxFigures.OwnPension => "the pension deduction".Translate(),
        IndiaIncomeTaxFigures.HealthInsurance => "the health insurance deduction".Translate(),
        IndiaIncomeTaxFigures.HomeLoanInterest => "the home loan interest deduction".Translate(),
        _ => figure,
    };

    private static string CantWorkOut(IndiaPayrollNotSupportedException ex) =>
        "Argo Books can't work out this pay run: {0}".TranslateFormat(ex.Message);

    private static bool IsWelfareFund(IndiaStatutoryLine line) =>
        line.Code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) && line.Employee + line.Employer != 0m;

    /// <summary>The full monthly salary in force, without overtime or one-off pay.</summary>
    private static decimal MonthlyPay(IndiaPayLine india) =>
        india.Earnings.Where(e => e.PaidAs == IndiaComponentPaidAs.Monthly).Sum(e => e.MonthlyRate);

    private static string RupeesExact(decimal amount) => MoneyFormat.Format(amount, "INR", "₹", 2);

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static DateTime MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    #endregion
}
