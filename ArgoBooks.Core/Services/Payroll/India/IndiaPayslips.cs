using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Puts an Indian payslip together from a pay run line's stored figures, so a reprint matches what the employee was given.</summary>
public static class IndiaPayslips
{
    public static IndiaPayslip For(CompanyData data, PayRun run, PayRunLine line)
    {
        var company = data.Settings.Company;
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        List<PayRunLine> earlier = IndiaPayrollService.EarlierThisTaxYear(data, line.EmployeeId, run);
        List<PayRunLine> yearToDate = [.. earlier, line];
        int days = (run.PeriodEnd.Date - run.PeriodStart.Date).Days + 1;

        IndiaPayLine? india = line.India;

        // Components paid earlier in the year but not this month still print, so the year's gross adds up.
        List<IndiaPayslipLine> earnings = india is { Earnings.Count: > 0 }
            ? [.. yearToDate.SelectMany(l => l.India?.Earnings ?? [])
                .OrderBy(e => india.Earnings.FindIndex(own => string.Equals(own.ComponentId, e.ComponentId, StringComparison.OrdinalIgnoreCase)) is var at and >= 0 ? at : int.MaxValue)
                .GroupBy(e => e.ComponentId, StringComparer.OrdinalIgnoreCase)
                .Select(g => india.Earnings.FirstOrDefault(e => string.Equals(e.ComponentId, g.Key, StringComparison.OrdinalIgnoreCase)) is { } own
                    ? new IndiaPayslipLine(own.Name, ComponentAmount(line, g.Key), yearToDate.Sum(l => ComponentAmount(l, g.Key)),
                        own.PaidAs == IndiaComponentPaidAs.Monthly ? own.MonthlyRate : null)
                    : new IndiaPayslipLine(g.Last().Name, 0m, yearToDate.Sum(l => ComponentAmount(l, g.Key))))]
            :
            [
                new("Salary", line.BasePay, yearToDate.Sum(l => l.BasePay)),
                new("Bonus", line.Bonus, yearToDate.Sum(l => l.Bonus)),
            ];

        // One row per kind of deduction in the order Form V lists them, so a month without one still shows what the year has taken.
        List<IndiaPayslipLine> deductions = yearToDate
            .SelectMany(l => l.India?.Statutory ?? [])
            .Where(s => s.Employee != 0)
            .OrderBy(s => DeductionOrder(s.Code))
            .Select(s => s.Name)
            .Distinct()
            .Select(name => new IndiaPayslipLine(name,
                EmployeeAmount(line, name),
                yearToDate.Sum(l => EmployeeAmount(l, name))))
            .ToList();
        if (india != null && !deductions.Any(d => d.Name == IndiaSalaryTds.LineName))
        {
            deductions.Add(new IndiaPayslipLine(IndiaSalaryTds.LineName, 0m, 0m));
        }

        IndiaEmployee? details = employee?.India;
        return new IndiaPayslip
        {
            CompanyName = company.Name,
            CompanyAddress = [company.Address ?? string.Empty, CityLine(company.City, company.PostalCode, company.ProvinceState)],
            PeriodStart = run.PeriodStart,
            PeriodEnd = run.PeriodEnd,
            PayDate = run.PayDate,
            EmployeeName = line.EmployeeName,
            Designation = details?.JobTitle ?? string.Empty,
            FatherOrSpouseName = details?.FatherOrSpouseName ?? string.Empty,
            Pan = details?.Pan ?? string.Empty,
            Uan = details?.Uan ?? string.Empty,
            EsiNumber = details?.EsiNumber ?? string.Empty,
            BankAccount = details == null ? string.Empty : BankAccount(details.BankAccount, details.Ifsc),
            DateJoined = employee?.StartDate,
            DaysInMonth = india is { DaysInMonth: > 0 } ? india.DaysInMonth : days,
            DaysPaid = india is { DaysInMonth: > 0 } ? india.DaysPaid : days,
            DaysWithoutPay = india?.DaysWithoutPay ?? 0m,
            OvertimeHours = india?.OvertimeHours ?? 0m,
            Earnings = earnings,
            Deductions = deductions,
            EmployerCosts = EmployerCosts(line),
            TaxYear = IndiaTaxYear.Label(run.PayDate),
            NewTaxRegime = (line.India?.IncomeTax?.Regime ?? employee?.India?.TaxRegime) != IndiaTaxRegime.Old,
            TaxForYear = line.India?.IncomeTax is { TaxForYear: > 0m } tax ? tax.TaxForYear : null,
            TaxTakenSoFar = line.India?.IncomeTax?.TakenSoFar ?? 0m,
            RateEdition = run.RateEditionId,
        };
    }

    /// <summary>The address's last line as Indian letters write it, such as "Pune 411004, Maharashtra".</summary>
    private static string CityLine(string? city, string? pin, string? state) =>
        string.Join(", ", new[]
        {
            string.Join(" ", new[] { city, pin }.Where(p => !string.IsNullOrWhiteSpace(p))),
            string.IsNullOrWhiteSpace(state) ? null : RegionCodes.NameOf("India", state.Trim()),
        }.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>The employer's share of the line under the short names the payslip and the pay run review print; the PF admin charge is the business's own cost, so it is left out.</summary>
    public static List<IndiaEmployerCost> EmployerCosts(PayRunLine line) =>
        (line.India?.Statutory ?? [])
            .Where(s => s.Employer != 0 && s.Code != IndiaStatutoryCodes.PfAdmin)
            .OrderBy(s => EmployerOrder(s.Code))
            .GroupBy(s => EmployerName(s))
            .Select(g => new IndiaEmployerCost(g.Key, g.Sum(s => s.Employer)))
            .ToList();

    /// <summary>The bank the IFSC names and the account's last four digits, such as "HDFC Bank ···4521".</summary>
    public static string BankAccount(string account, string ifsc)
    {
        string digits = account.Trim();
        if (digits.Length == 0)
        {
            return string.Empty;
        }

        string last = digits.Length > 4 ? digits[^4..] : digits;
        string code = ifsc.Trim().Length >= 4 ? ifsc.Trim()[..4].ToUpperInvariant() : string.Empty;
        string bank = Banks.GetValueOrDefault(code, code);
        return bank.Length > 0 ? $"{bank} ···{last}" : $"···{last}";
    }

    /// <summary>Banks by the first four letters of their IFSC, as the Reserve Bank assigns them.</summary>
    private static readonly Dictionary<string, string> Banks = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SBIN"] = "State Bank of India",
        ["HDFC"] = "HDFC Bank",
        ["ICIC"] = "ICICI Bank",
        ["UTIB"] = "Axis Bank",
        ["KKBK"] = "Kotak Mahindra Bank",
        ["PUNB"] = "Punjab National Bank",
        ["BARB"] = "Bank of Baroda",
        ["CNRB"] = "Canara Bank",
        ["UBIN"] = "Union Bank of India",
        ["BKID"] = "Bank of India",
        ["IDIB"] = "Indian Bank",
        ["IOBA"] = "Indian Overseas Bank",
        ["MAHB"] = "Bank of Maharashtra",
        ["UCBA"] = "UCO Bank",
        ["CBIN"] = "Central Bank of India",
        ["PSIB"] = "Punjab & Sind Bank",
        ["IBKL"] = "IDBI Bank",
        ["YESB"] = "Yes Bank",
        ["INDB"] = "IndusInd Bank",
        ["IDFB"] = "IDFC FIRST Bank",
        ["FDRL"] = "Federal Bank",
        ["KARB"] = "Karnataka Bank",
        ["KVBL"] = "Karur Vysya Bank",
        ["SIBL"] = "South Indian Bank",
        ["CIUB"] = "City Union Bank",
        ["TMBL"] = "Tamilnad Mercantile Bank",
        ["RATN"] = "RBL Bank",
        ["DCBL"] = "DCB Bank",
        ["BDBL"] = "Bandhan Bank",
        ["AUBL"] = "AU Small Finance Bank",
        ["ESFB"] = "Equitas Small Finance Bank",
        ["UJVN"] = "Ujjivan Small Finance Bank",
        ["JAKA"] = "J&K Bank",
        ["DLXB"] = "Dhanlaxmi Bank",
        ["CSBK"] = "CSB Bank",
        ["IPOS"] = "India Post Payments Bank",
        ["AIRP"] = "Airtel Payments Bank",
        ["SCBL"] = "Standard Chartered Bank",
        ["HSBC"] = "HSBC",
        ["CITI"] = "Citibank",
        ["DBSS"] = "DBS Bank India",
    };

    private static int DeductionOrder(string code) => code switch
    {
        IndiaStatutoryCodes.ProvidentFund => 0,
        IndiaStatutoryCodes.Esi => 1,
        _ when code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal) => 2,
        _ when code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) => 3,
        IndiaStatutoryCodes.Tds => 5,
        _ => 4,
    };

    private static int EmployerOrder(string code) => code switch
    {
        IndiaStatutoryCodes.Pension => 0,
        IndiaStatutoryCodes.ProvidentFund => 1,
        IndiaStatutoryCodes.Edli => 2,
        IndiaStatutoryCodes.Esi => 3,
        _ when code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) => 4,
        _ => 5,
    };

    private static string EmployerName(IndiaStatutoryLine line) => line.Code switch
    {
        IndiaStatutoryCodes.Pension => "PF pension",
        IndiaStatutoryCodes.ProvidentFund => "PF",
        IndiaStatutoryCodes.Edli => "EDLI",
        IndiaStatutoryCodes.Esi => "ESI",
        _ when line.Code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) => "LWF",
        _ => line.Name,
    };

    private static decimal ComponentAmount(PayRunLine line, string componentId) =>
        line.India?.Earnings.Where(e => string.Equals(e.ComponentId, componentId, StringComparison.OrdinalIgnoreCase)).Sum(e => e.Amount) ?? 0m;

    private static decimal EmployeeAmount(PayRunLine line, string name) =>
        line.India?.Statutory.Where(s => s.Name == name).Sum(s => s.Employee) ?? 0m;
}
