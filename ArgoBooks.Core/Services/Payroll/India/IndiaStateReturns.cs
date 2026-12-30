using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.India;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>One period of a state return: the months it covers, when it is due, and what the pay runs took in it.</summary>
/// <param name="Key">How a filed mark names the period, such as "MH|Form A-1|2026-12".</param>
/// <param name="Employee">The amount taken from pay in the period.</param>
/// <param name="Employer">The employer's own share, which only the welfare funds have.</param>
public sealed record IndiaStateReturnPeriod(string Key, DateTime Start, DateTime End, DateTime Due, decimal Employee, decimal Employer, IndiaFiledPayrollReturn? Filed)
{
    public decimal Total => Employee + Employer;

    public bool HasEnded(DateTime today) => today.Date > End.Date;

    public bool IsLate(DateTime today) => Filed == null && today.Date > Due.Date;
}

/// <summary>What the business pays each year on its own account under the state's Professional Tax, such as Maharashtra's PTEC.</summary>
public sealed record IndiaBusinessOwnTax(string Name, decimal Amount, DateTime Due, bool Checked);

/// <summary>A state's Professional Tax or Labour Welfare Fund return for the tax year, with each period it is filed for.</summary>
/// <param name="Fund">The welfare fund's id where the state has more than one, otherwise blank.</param>
/// <param name="DueChecked">False when the return's due date was not read on an official page.</param>
/// <param name="FiguresChecked">False when the state's amounts were not read on an official page.</param>
/// <param name="Registration">The business's registration for the levy, such as its PTRC, from payroll setup.</param>
public sealed record IndiaStateReturn(
    IndiaPayrollReturnKind Kind, string State, string Fund, string LevyName, string AgencyName, string Form, bool DueChecked, bool FiguresChecked,
    string? RegistrationName, string? Registration, IReadOnlyList<IndiaStateReturnPeriod> Periods, IndiaBusinessOwnTax? BusinessTax)
{
    /// <summary>The statutory code the pay runs' lines carry, such as "pt:MH".</summary>
    public string Code => Kind == IndiaPayrollReturnKind.ProfessionalTax ? IndiaStatutoryCodes.ProfessionalTax(State) : IndiaStatutoryCodes.LabourWelfareFund(State);

    /// <summary>The period to act on: the earliest started one not yet filed, or the latest when all are filed.</summary>
    public IndiaStateReturnPeriod? Current => Periods.FirstOrDefault(p => p.Filed == null) ?? Periods.LastOrDefault();
}

/// <summary>The returns each state's Professional Tax and Labour Welfare Fund asks for, worked out from the state rule files and the pay runs.</summary>
public static class IndiaStateReturns
{
    /// <summary>The returns for the tax year in every state with staff or pay run lines, each with the periods that have started by today, earliest first.</summary>
    public static IReadOnlyList<IndiaStateReturn> For(CompanyData data, IndiaPayrollRateTable table, int taxYear, DateTime today)
    {
        DateTime start = new(taxYear, 4, 1);
        DateTime end = start.AddYears(1).AddDays(-1);
        IndiaStateLevySetup levies = data.Settings.Company.IndiaPayroll?.StateLevies ?? new IndiaStateLevySetup();
        List<IndiaStatutoryLine> taken = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PeriodEnd.Date >= start.AddYears(-1) && r.PeriodEnd.Date <= end)
            .SelectMany(r => r.Lines)
            .SelectMany(l => l.India?.Statutory ?? [])
            .ToList();
        Dictionary<string, int> staff = IndiaWorkStates.Staff(data);
        var states = IndiaWorkStates.Of(data)
            .Concat(taken.Select(s => StateOf(s.Code)).OfType<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => RegionCodes.NameOf("India", s), StringComparer.CurrentCulture)
            .ToList();

        var returns = new List<IndiaStateReturn>();
        foreach (string state in states)
        {
            string ptCode = IndiaStatutoryCodes.ProfessionalTax(state);
            bool ptTaken = taken.Any(s => Is(s.Code, ptCode));
            if ((ptTaken || !levies.ProfessionalTaxOff.Contains(state, StringComparer.OrdinalIgnoreCase))
                && table.ProfessionalTaxFor(state, end) is { Levied: true } pt)
            {
                decimal lastYearTax = IndiaPayrollDues.LastYearProfessionalTax(data, state, start);
                int? count = staff.TryGetValue(state, out int c) ? c : null;
                List<IndiaLevyDue> dues = levies.ProfessionalTaxLumpSumStates.Contains(state, StringComparer.OrdinalIgnoreCase) && pt.LumpSum is { Dues.Count: > 0 } lump
                    ? lump.Dues
                    : pt.Dues.Where(d => d.AppliesTo(lastYearTax, count)).ToList();
                IndiaBusinessOwnTax? own = pt.BusinessOwnTax is { } business && business.AmountFor(staff.GetValueOrDefault(state), levies.BusinessKind, levies.Turnover) is > 0m and var amount
                    ? new IndiaBusinessOwnTax(business.Name, amount, business.DueDate(start), business.Checked)
                    : null;
                foreach (IndiaLevyDue due in Returns(dues))
                {
                    returns.Add(Return(data, IndiaPayrollReturnKind.ProfessionalTax, state, "", pt, due, levies, start, end, today, own));
                }
            }

            string lwfCode = IndiaStatutoryCodes.LabourWelfareFund(state);
            bool lwfTaken = taken.Any(s => Is(s.Code, lwfCode));
            if (!lwfTaken && levies.WelfareFundOff.Contains(state, StringComparer.OrdinalIgnoreCase))
                continue;

            // A state with more than one fund files each fund's return with its own board, so each one taken from pay gets its own.
            List<string> funds = table.LabourWelfareFundsOf(state);
            List<string> used = funds.Where(f => taken.Any(s => Is(s.Code, lwfCode) && FundOf(s.AgencyId) == f.ToLowerInvariant())).ToList();
            if (used.Count == 0 && !lwfTaken)
                used = [levies.WelfareFunds.GetValueOrDefault(state) ?? funds.FirstOrDefault() ?? ""];
            foreach (string fund in used.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (table.LabourWelfareFundFor(state, end, fund) is not { Levied: true } lwf)
                    continue;
                int? count = staff.TryGetValue(state, out int c) ? c : null;
                foreach (IndiaLevyDue due in Returns(lwf.Dues.Where(d => d.AppliesTo(staff: count))))
                {
                    returns.Add(Return(data, IndiaPayrollReturnKind.LabourWelfareFund, state, lwf.Fund, lwf, due, levies, start, end, today, null));
                }
            }
        }

        return returns;
    }

    public static IndiaFiledPayrollReturn MarkFiled(CompanyData data, IndiaPayrollReturnKind kind, string key, DateTime filedOn, string reference)
    {
        IndiaPayrollFilingRecords records = IndiaSalaryTdsReturns.Records(data);
        records.Returns.RemoveAll(r => r.Kind == kind && r.Key == key);
        var filed = new IndiaFiledPayrollReturn { Kind = kind, Key = key, FiledOn = filedOn.Date, Reference = reference.Trim() };
        records.Returns.Add(filed);
        return filed;
    }

    public static void UnmarkFiled(CompanyData data, IndiaPayrollReturnKind kind, string key)
    {
        data.IndiaPayrollFilings?.Returns.RemoveAll(r => r.Kind == kind && r.Key == key);
        IndiaSalaryTdsReturns.Tidy(data);
    }

    /// <summary>The period laid out as a worksheet to fill the state's form from: the amounts by rate and by employee, and the payments made.</summary>
    public static IndiaWorksheet Worksheet(CompanyData data, IndiaStateReturn ret, IndiaStateReturnPeriod period, ITranslationProvider? translations = null)
    {
        ITranslationProvider t = translations ?? DefaultTranslationProvider.Instance;
        bool pt = ret.Kind == IndiaPayrollReturnKind.ProfessionalTax;
        List<(PayRun Run, PayRunLine Line, IndiaStatutoryLine Levy)> lines = Lines(data, ret, period.Start, period.End);

        var fields = new List<IndiaWorksheetField>
        {
            new(t.Translate("Employer"), data.Settings.Company.Name),
            new(ret.RegistrationName ?? t.Translate("Registration"), string.IsNullOrWhiteSpace(ret.Registration) ? t.Translate("Not set") : ret.Registration),
            new(t.Translate("Return period"), Period(period, t)),
            new(t.Translate("Due"), IndiaSalaryStatements.Date(period.Due)),
            new(t.Translate("Paid to"), ret.AgencyName),
            new(t.Translate("Employees"), lines.Select(l => l.Line.EmployeeId).Distinct().Count().ToString(CultureInfo.InvariantCulture)),
        };

        var sections = new List<IndiaWorksheetSection>();
        if (pt)
        {
            var byRate = lines
                .GroupBy(l => l.Levy.Employee)
                .OrderBy(g => g.Key)
                .Select(g => new IndiaWorksheetRow("", string.Format(t.Translate("{0} a month"), Rupees(g.Key)),
                    [g.Count().ToString(CultureInfo.InvariantCulture), Money(g.Sum(l => l.Levy.Employee))]))
                .ToList();
            byRate.Add(new IndiaWorksheetRow("", t.Translate("Total"), [lines.Count.ToString(CultureInfo.InvariantCulture), Money(period.Employee)], Bold: true));
            sections.Add(new IndiaWorksheetSection(t.Translate("TAX BY MONTHLY AMOUNT"), [t.Translate("Deductions"), t.Translate("Tax")], byRate));
        }

        var byEmployee = lines
            .GroupBy(l => l.Line.EmployeeId)
            .Select(g => (Name: data.Employees.FirstOrDefault(e => e.Id == g.Key)?.Name ?? g.First().Line.EmployeeName, Rows: g.ToList()))
            .OrderBy(e => e.Name, StringComparer.CurrentCulture)
            .Select(e => pt
                ? new IndiaWorksheetRow("", e.Name, [e.Rows.Count.ToString(CultureInfo.InvariantCulture), Money(e.Rows.Sum(r => r.Line.GrossPay)), Money(e.Rows.Sum(r => r.Levy.Employee))])
                : new IndiaWorksheetRow("", e.Name, [Money(e.Rows.Sum(r => r.Line.GrossPay)), Money(e.Rows.Sum(r => r.Levy.Employee)), Money(e.Rows.Sum(r => r.Levy.Employer))]))
            .ToList();
        byEmployee.Add(pt
            ? new IndiaWorksheetRow("", t.Translate("Total"), [lines.Count.ToString(CultureInfo.InvariantCulture), Money(lines.Sum(l => l.Line.GrossPay)), Money(period.Employee)], Bold: true)
            : new IndiaWorksheetRow("", t.Translate("Total"), [Money(lines.Sum(l => l.Line.GrossPay)), Money(period.Employee), Money(period.Employer)], Bold: true));
        sections.Add(new IndiaWorksheetSection(t.Translate("BY EMPLOYEE"),
            pt ? [t.Translate("Months"), t.Translate("Gross pay"), t.Translate("Tax")] : [t.Translate("Gross pay"), t.Translate("Employee"), t.Translate("Employer")],
            byEmployee, ret.FiguresChecked ? null : t.Translate("Nobody has confirmed these amounts on an official page yet. Check them with the state before you file.")));

        var payments = lines
            .GroupBy(l => (Month: new DateTime(l.Run.PeriodEnd.Year, l.Run.PeriodEnd.Month, 1), l.Run))
            .GroupBy(g => g.Key.Month)
            .OrderBy(g => g.Key)
            .Select(month =>
            {
                List<DateTime?> paid = month.Select(r => PaidOn(data, r.Key.Run, r.First().Levy.AgencyId)).ToList();
                string paidOn = paid.All(p => p != null) ? IndiaSalaryStatements.Date(paid.Max()!.Value) : t.Translate("Not paid yet");
                return new IndiaWorksheetRow("", month.Key.ToString("MMMM yyyy", CultureInfo.InvariantCulture),
                    [paidOn, Money(month.Sum(r => r.Sum(l => l.Levy.Employee + l.Levy.Employer)))]);
            })
            .ToList();
        if (payments.Count > 0)
        {
            payments.Add(new IndiaWorksheetRow("", t.Translate("Total"), ["", Money(period.Total)], Bold: true));
            sections.Add(new IndiaWorksheetSection(t.Translate("PAYMENTS"), [t.Translate("Paid on"), t.Translate("Amount")], payments));
        }

        if (ret.BusinessTax is { } own)
        {
            sections.Add(new IndiaWorksheetSection(t.Translate("THE BUSINESS'S OWN TAX"), [t.Translate("Due"), t.Translate("Amount")],
                [new IndiaWorksheetRow("", own.Name, [IndiaSalaryStatements.Date(own.Due), Money(own.Amount)])],
                t.Translate("Paid on its own account each year, apart from the tax taken from salaries.")));
        }

        return new IndiaWorksheet
        {
            Title = Title(ret, t),
            Subtitle = string.Format(t.Translate("{0} · due {1}"), Period(period, t), IndiaSalaryStatements.Date(period.Due)),
            Header = IndiaSalaryStatements.Header(data),
            Fields = fields,
            Sections = sections,
            Footer = ret.DueChecked
                ? t.Translate("Worked out by Argo Books from the pay runs.")
                : t.Translate("Worked out by Argo Books from the pay runs. Check the due date with the state; nobody has confirmed it on an official page yet."),
        };
    }

    /// <summary>The return's name as the filings window and worksheet title show it, such as "Professional Tax return, Maharashtra (Form III)".</summary>
    public static string Title(IndiaStateReturn ret, ITranslationProvider? translations = null)
    {
        ITranslationProvider t = translations ?? DefaultTranslationProvider.Instance;
        string state = RegionCodes.NameOf("India", ret.State);
        return string.Format(t.Translate("{0} return, {1} ({2})"), t.Translate(ret.LevyName), state, ret.Form);
    }

    /// <summary>The months a period covers, such as "July–December 2026" or "March 2026–February 2027".</summary>
    public static string Period(IndiaStateReturnPeriod period, ITranslationProvider? translations = null)
    {
        ITranslationProvider t = translations ?? DefaultTranslationProvider.Instance;
        string Month(DateTime d) => t.Translate(d.ToString("MMMM", CultureInfo.InvariantCulture));
        if (period.Start.Year == period.End.Year && period.Start.Month == period.End.Month)
            return $"{Month(period.Start)} {period.Start.Year}";
        return period.Start.Year == period.End.Year
            ? $"{Month(period.Start)}–{Month(period.End)} {period.End.Year}"
            : $"{Month(period.Start)} {period.Start.Year}–{Month(period.End)} {period.End.Year}";
    }

    private static IndiaStateReturn Return(CompanyData data, IndiaPayrollReturnKind kind, string state, string fund, IndiaStateRates rates, IndiaLevyDue due,
        IndiaStateLevySetup levies, DateTime start, DateTime end, DateTime today, IndiaBusinessOwnTax? own)
    {
        string code = kind == IndiaPayrollReturnKind.ProfessionalTax ? IndiaStatutoryCodes.ProfessionalTax(state) : IndiaStatutoryCodes.LabourWelfareFund(state);
        string prefix = string.IsNullOrWhiteSpace(fund) ? state.ToUpperInvariant() : $"{state.ToUpperInvariant()}/{fund.ToLowerInvariant()}";
        var ret = new IndiaStateReturn(kind, state.ToUpperInvariant(), fund, rates.Name, rates.AgencyNameOrDefault(), due.Form!, due.Checked, rates.Checked,
            rates.EmployerRegistration?.Name, levies.Registrations.GetValueOrDefault(code), [], own);

        var periods = new List<IndiaStateReturnPeriod>();
        var seen = new HashSet<DateTime>();
        for (DateTime month = start; month <= end; month = month.AddMonths(1))
        {
            DateTime periodEnd = due.PeriodEnd(month);
            DateTime periodStart = due.PeriodStart(month);
            if (periodEnd > end || periodStart > today.Date || !seen.Add(periodEnd))
                continue;

            string key = $"{prefix}|{due.Form}|{periodEnd:yyyy-MM}";
            List<(PayRun Run, PayRunLine Line, IndiaStatutoryLine Levy)> lines = Lines(data, ret, periodStart, periodEnd);
            IndiaFiledPayrollReturn? filed = data.IndiaPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == kind && r.Key == key);
            periods.Add(new IndiaStateReturnPeriod(key, periodStart, periodEnd, due.DueDate(periodEnd), lines.Sum(l => l.Levy.Employee), lines.Sum(l => l.Levy.Employer), filed));
        }

        return ret with { Periods = periods };
    }

    /// <summary>The dues that are returns, one for each form.</summary>
    private static IEnumerable<IndiaLevyDue> Returns(IEnumerable<IndiaLevyDue> dues) =>
        dues.Where(d => d.Task != IndiaDueTask.Pay && !string.IsNullOrWhiteSpace(d.Form))
            .GroupBy(d => d.Form!, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First());

    /// <summary>The return's statutory lines from approved pay runs, the voided ones and their reversals included so they cancel, for wage months in the period.</summary>
    private static List<(PayRun Run, PayRunLine Line, IndiaStatutoryLine Levy)> Lines(CompanyData data, IndiaStateReturn ret, DateTime from, DateTime to) =>
        data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PeriodEnd.Date >= from.Date && r.PeriodEnd.Date <= to.Date)
            .SelectMany(r => r.Lines.SelectMany(l => (l.India?.Statutory ?? [])
                .Where(s => Is(s.Code, ret.Code) && (ret.Kind == IndiaPayrollReturnKind.ProfessionalTax || FundOf(s.AgencyId) == ret.Fund.ToLowerInvariant()))
                .Select(s => (Run: r, Line: l, Levy: s))))
            .Where(p => p.Levy.Employee + p.Levy.Employer != 0m)
            .ToList();

    private static DateTime? PaidOn(CompanyData data, PayRun run, string agencyId)
    {
        if (run.Status == PayRunStatus.Void || run.VoidsPayRunId != null)
            return run.PayDate.Date;
        return run.IndiaRemittanceExpenseIds?.GetValueOrDefault(agencyId) is { Length: > 0 } id && data.Expenses.FirstOrDefault(e => e.Id == id) is { } expense
            ? expense.Date.Date
            : null;
    }

    private static string? StateOf(string code) =>
        code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal) ? code[IndiaStatutoryCodes.ProfessionalTaxPrefix.Length..]
        : code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) ? code[IndiaStatutoryCodes.LabourWelfareFundPrefix.Length..]
        : null;

    private static string FundOf(string agencyId)
    {
        int slash = agencyId.IndexOf('/');
        return slash >= 0 ? agencyId[(slash + 1)..].ToLowerInvariant() : "";
    }

    private static bool Is(string code, string expected) => string.Equals(code, expected, StringComparison.OrdinalIgnoreCase);

    private static string Money(decimal value) => MoneyFormat.Number(value, "INR", 0);

    private static string Rupees(decimal value) => MoneyFormat.Format(value, "INR", "₹", 0);
}
