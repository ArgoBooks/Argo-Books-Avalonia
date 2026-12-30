using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>One line of a settlement, its words put together in the reader's language when shown.</summary>
public sealed record IndiaStatementRow(Func<ITranslationProvider, string> Label, decimal Amount);

/// <summary>A full and final settlement as the statement prints it and the settlement window lists it.</summary>
public sealed class IndiaSettlementStatement
{
    public string CompanyName { get; init; } = string.Empty;

    public List<string> CompanyAddress { get; init; } = [];

    public string EmployeeName { get; init; } = string.Empty;

    public string Designation { get; init; } = string.Empty;

    public string Uan { get; init; } = string.Empty;

    public string Pan { get; init; } = string.Empty;

    public string BankAccount { get; init; } = string.Empty;

    public DateTime? DateJoined { get; init; }

    public required IndiaSettlement Settlement { get; init; }

    public DateTime PayDate { get; init; }

    public List<IndiaStatementRow> Earnings { get; init; } = [];

    /// <summary>The statutory deductions, income tax always among them.</summary>
    public List<IndiaStatementRow> Deductions { get; init; } = [];

    /// <summary>Amounts the business keeps back, such as notice not served and advances.</summary>
    public List<IndiaStatementRow> Recoveries { get; init; } = [];

    public decimal Gross { get; init; }

    public decimal NetPay { get; init; }

    public decimal GratuityTaxFree { get; init; }

    public decimal LeaveTaxFree { get; init; }

    public decimal RetrenchmentTaxFree { get; init; }

    public string RateEdition { get; init; } = string.Empty;

    public decimal TotalDeductions => Deductions.Sum(d => d.Amount) + Recoveries.Sum(r => r.Amount);
}

/// <summary>Puts a settlement statement together from the pay run line's stored figures, so a reprint matches what was paid.</summary>
public static class IndiaSettlementStatements
{
    public static IndiaSettlementStatement For(CompanyData data, PayRun run, PayRunLine line)
    {
        var company = data.Settings.Company;
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        IndiaPayLine india = line.India ?? new IndiaPayLine();
        IndiaSettlement settlement = india.Settlement ?? new IndiaSettlement { LastWorkingDay = run.PeriodEnd, PayBy = run.PayDate };
        IndiaEmployee? details = employee?.India;

        return new IndiaSettlementStatement
        {
            CompanyName = company.Name,
            CompanyAddress = [.. new[] { company.Address, string.Join(" ", new[] { company.City, company.PostalCode }.Where(p => !string.IsNullOrWhiteSpace(p))) }
                .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!)],
            EmployeeName = line.EmployeeName,
            Designation = details?.JobTitle ?? string.Empty,
            Uan = details?.Uan ?? string.Empty,
            Pan = details?.Pan ?? string.Empty,
            BankAccount = details == null ? string.Empty : IndiaPayslips.BankAccount(details.BankAccount, details.Ifsc),
            DateJoined = employee?.StartDate,
            Settlement = settlement,
            PayDate = run.PayDate,
            Earnings = Earnings(run, india, settlement, employee),
            Deductions = Deductions(run, india),
            Recoveries = [.. (india.Recoveries ?? []).Select(r => new IndiaStatementRow(t => RecoveryName(t, r, settlement), r.Amount))],
            Gross = line.GrossPay,
            NetPay = line.NetPay,
            GratuityTaxFree = Exempt(india, IndiaSalaryComponent.GratuityId),
            LeaveTaxFree = Exempt(india, IndiaSalaryComponent.LeaveNotTakenId),
            RetrenchmentTaxFree = Exempt(india, IndiaSalaryComponent.RetrenchmentId),
            RateEdition = run.RateEditionId,
        };
    }

    /// <summary>The settlement's earnings: pay for the days worked, leave, notice, bonus and gratuity, with a line saying why bonus or gratuity is not paid.</summary>
    public static List<IndiaStatementRow> Earnings(PayRun run, IndiaPayLine india, IndiaSettlement settlement, Employee? employee)
    {
        var rows = new List<IndiaStatementRow>();
        decimal days = india.Earnings.Where(e => !IndiaFinalSettlement.IsSettlementComponent(e.ComponentId)).Sum(e => e.Amount);
        if (!settlement.GratuityOnly && (india.DaysPaid > 0m || days != 0m))
        {
            DateTime start = run.PeriodStart.Date, end = run.PeriodEnd.Date;
            string month = end.ToString("MMMM", CultureInfo.InvariantCulture);
            string paid = india.DaysPaid.ToString("0.##", CultureInfo.InvariantCulture);
            string inMonth = india.DaysInMonth.ToString(CultureInfo.InvariantCulture);
            rows.Add(new IndiaStatementRow(t => start == end
                ? string.Format(t.Translate("Pay for {0} {1} ({2} of {3} days)"), start.Day, t.Translate(month), paid, inMonth)
                : string.Format(t.Translate("Pay for {0}–{1} {2} ({3} of {4} days)"), start.Day, end.Day, t.Translate(month), paid, inMonth), days));
        }

        decimal leave = Amount(india, IndiaSalaryComponent.LeaveNotTakenId);
        if (leave != 0m)
        {
            string count = Count(settlement.LeaveDays);
            rows.Add(new IndiaStatementRow(t => string.Format(t.Translate("Leave not taken ({0} days)"), count), leave));
        }

        decimal notice = Amount(india, IndiaSalaryComponent.NoticePayId);
        if (notice != 0m)
        {
            string count = Count(settlement.NoticePaidDays);
            rows.Add(new IndiaStatementRow(t => string.Format(t.Translate("Pay in place of notice ({0} days)"), count), notice));
        }

        decimal retrenchment = Amount(india, IndiaSalaryComponent.RetrenchmentId);
        if (retrenchment != 0m)
        {
            int years = settlement.RetrenchmentYears;
            rows.Add(new IndiaStatementRow(t => years == 1
                ? t.Translate("Retrenchment compensation for 1 year of service")
                : string.Format(t.Translate("Retrenchment compensation for {0} years of service"), years), retrenchment));
        }
        else if (settlement is { Reason: IndiaLeavingReason.Retrenched, GratuityOnly: false })
        {
            rows.Add(new IndiaStatementRow(t => t.Translate("Retrenchment compensation: none, as it needs a year of service"), 0m));
        }

        if (!settlement.GratuityOnly)
            AddBonus(rows, india, settlement);
        AddGratuity(rows, india, settlement, employee);
        return rows;
    }

    private static void AddBonus(List<IndiaStatementRow> rows, IndiaPayLine india, IndiaSettlement settlement)
    {
        decimal bonus = Amount(india, IndiaSalaryComponent.SettlementBonusId);
        string year = settlement.BonusYear ?? IndiaTaxYear.Label(settlement.LastWorkingDay);
        string percent = settlement.BonusPercent.ToString("0.##", CultureInfo.InvariantCulture) + "%";
        decimal previous = Amount(india, IndiaSalaryComponent.SettlementPreviousBonusId);
        if (previous != 0m && settlement.PreviousBonusYear is { } previousYear)
            rows.Add(new IndiaStatementRow(t => string.Format(t.Translate("Bonus for {0} ({1})"), previousYear, percent), previous));
        Func<ITranslationProvider, string>? label = settlement.BonusStatus switch
        {
            _ when bonus != 0m => t => string.Format(t.Translate("Bonus for {0} so far ({1})"), year, percent),
            IndiaBonusStatus.Eligible => t => string.Format(t.Translate("Bonus for {0}: already paid"), year),
            IndiaBonusStatus.WagesOver => t => t.Translate("Bonus: none, as wages are over the bonus ceiling"),
            IndiaBonusStatus.TooFewDays => t => t.Translate("Bonus: none, as it needs 30 days' work in the year"),
            IndiaBonusStatus.Disqualified => t => t.Translate("Bonus: none after dismissal for misconduct"),
            _ => null,
        };
        if (label != null)
            rows.Add(new IndiaStatementRow(label, bonus));
    }

    private static void AddGratuity(List<IndiaStatementRow> rows, IndiaPayLine india, IndiaSettlement settlement, Employee? employee)
    {
        decimal gratuity = Amount(india, IndiaSalaryComponent.GratuityId);
        int needs = settlement.GratuityNeedsYears;
        IndiaGender? gender = employee?.India?.Gender;
        string first = FirstName(employee?.Name ?? string.Empty);
        if (gratuity != 0m)
        {
            int years = settlement.GratuityYears;
            rows.Add(new IndiaStatementRow(t => years == 1
                ? t.Translate("Gratuity for 1 year of service")
                : string.Format(t.Translate("Gratuity for {0} years of service"), years), gratuity));
        }
        else if (settlement is { GratuityLater: true, Gratuity: > 0m })
        {
            string due = settlement.GratuityPayBy is { } by ? by.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) : string.Empty;
            string amount = MoneyFormat.Format(settlement.Gratuity, "INR", "₹", 0);
            rows.Add(new IndiaStatementRow(t => string.Format(t.Translate("Gratuity of {0} paid separately, by {1}"), amount, due), 0m));
        }
        else if (settlement.GratuityStatus == IndiaGratuityStatus.TooSoon)
        {
            rows.Add(new IndiaStatementRow(t =>
            {
                string length = ServiceText(t, settlement.ServiceYears, settlement.ServiceMonths);
                return gender switch
                {
                    IndiaGender.Male => string.Format(t.Translate("Gratuity: not due. He has {0}; it needs {1}."), length, needs),
                    IndiaGender.Female => string.Format(t.Translate("Gratuity: not due. She has {0}; it needs {1}."), length, needs),
                    _ => string.Format(t.Translate("Gratuity: not due. {0} has {1}; it needs {2}."), first, length, needs),
                };
            }, 0m));
        }
        else if (settlement.GratuityStatus == IndiaGratuityStatus.Forfeited)
        {
            rows.Add(new IndiaStatementRow(t => t.Translate("Gratuity: forfeited on dismissal for misconduct"), 0m));
        }
    }

    /// <summary>The employee's deductions in the order Form V lists them, with income tax shown even when nothing is taken.</summary>
    public static List<IndiaStatementRow> Deductions(PayRun run, IndiaPayLine india)
    {
        string month = run.PeriodEnd.ToString("MMMM", CultureInfo.InvariantCulture);
        var rows = india.Statutory
            .Where(s => s.Employee != 0m && s.Code != IndiaStatutoryCodes.Tds)
            .OrderBy(s => Order(s.Code))
            .GroupBy(s => s.Code)
            .Select(g =>
            {
                IndiaStatutoryLine s = g.First();
                decimal amount = g.Sum(x => x.Employee);
                return s.Code switch
                {
                    IndiaStatutoryCodes.ProvidentFund => new IndiaStatementRow(t => t.Translate("PF"), amount),
                    IndiaStatutoryCodes.Esi => new IndiaStatementRow(t => t.Translate("ESI"), amount),
                    _ when s.Code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal) =>
                        new IndiaStatementRow(t => string.Format(t.Translate("{0} ({1})"), t.Translate(s.Name), t.Translate(month)), amount),
                    _ => new IndiaStatementRow(t => t.Translate(s.Name), amount),
                };
            })
            .ToList();
        decimal tds = india.Statutory.Where(s => s.Code == IndiaStatutoryCodes.Tds).Sum(s => s.Employee);
        rows.Add(new IndiaStatementRow(t => t.Translate(IndiaSalaryTds.LineName), tds));
        return rows;
    }

    /// <summary>Years and months as "3 years 10 months", leaving out a part that is nothing.</summary>
    public static string ServiceText(ITranslationProvider t, int years, int months)
    {
        var parts = new List<string>();
        if (years > 0)
            parts.Add(years == 1 ? t.Translate("1 year") : string.Format(t.Translate("{0} years"), years));
        if (months > 0 || years == 0)
            parts.Add(months == 1 ? t.Translate("1 month") : string.Format(t.Translate("{0} months"), months));
        return string.Join(" ", parts);
    }

    private static string RecoveryName(ITranslationProvider t, IndiaRecovery recovery, IndiaSettlement settlement) => recovery.Code switch
    {
        IndiaRecovery.NoticeCode => string.Format(t.Translate("Notice not served ({0} days)"), Count(settlement.NoticeShortDays)),
        IndiaRecovery.AdvanceCode => t.Translate("Advances recovered"),
        _ => t.Translate(recovery.Name),
    };

    private static decimal Amount(IndiaPayLine india, string componentId) =>
        india.Earnings.Where(e => string.Equals(e.ComponentId, componentId, StringComparison.OrdinalIgnoreCase)).Sum(e => e.Amount);

    private static decimal Exempt(IndiaPayLine india, string componentId) =>
        india.Earnings.Where(e => string.Equals(e.ComponentId, componentId, StringComparison.OrdinalIgnoreCase)).Sum(e => e.TaxExempt);

    private static string Count(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string FirstName(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;

    private static int Order(string code) => code switch
    {
        IndiaStatutoryCodes.ProvidentFund => 0,
        IndiaStatutoryCodes.Esi => 1,
        _ when code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal) => 2,
        _ when code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) => 3,
        _ => 4,
    };
}
