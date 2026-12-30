using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Adds approved South African pay runs with hand-made lines straight to a company, for tests that must not depend on the pay engine.</summary>
internal static class ZaTestRuns
{
    /// <summary>An approved run for the calendar month of the pay date.</summary>
    public static PayRun Add(CompanyData data, DateTime payDate, params PayRunLine[] lines)
    {
        var first = new DateTime(payDate.Year, payDate.Month, 1);
        return Add(data, payDate, first, first.AddMonths(1).AddDays(-1), lines);
    }

    public static PayRun Add(CompanyData data, DateTime payDate, DateTime periodStart, DateTime periodEnd, params PayRunLine[] lines)
    {
        var run = new PayRun
        {
            Id = $"PR-{data.PayRuns.Count + 1:D3}",
            PayDate = payDate,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            Status = PayRunStatus.Approved,
            RateEditionId = "ZA-2027",
            ApprovedAt = payDate,
            Lines = [.. lines],
        };
        foreach (PayRunLine line in run.Lines)
        {
            line.Za!.TaxYear = ZaTaxYear.For(payDate);
        }

        data.PayRuns.Add(run);
        return run;
    }

    /// <summary>A line whose gross is its cash items, whose remuneration is every item's taxable part, and whose net is the gross less the employee's statutory amounts.</summary>
    public static PayRunLine Line(
        Employee employee, int periodsInYear, decimal ordinaryHours, IEnumerable<ZaPayItem> items, IEnumerable<PayrollStatutoryLine> statutory,
        decimal uifCapped = 0m, decimal medicalCreditUsed = 0m)
    {
        List<ZaPayItem> itemList = [.. items];
        List<PayrollStatutoryLine> statutoryList = [.. statutory];
        decimal gross = itemList.Where(i => i.InGross).Sum(i => i.Amount);
        decimal paye = statutoryList.Where(s => s.Code == ZaStatutoryCodes.Paye).Sum(s => s.Employee);
        return new PayRunLine
        {
            EmployeeId = employee.Id,
            EmployeeName = employee.Name,
            PayPeriodsPerYear = periodsInYear,
            GrossPay = gross,
            NetPay = gross - statutoryList.Sum(s => s.Employee),
            Za = new ZaPayLine
            {
                Frequency = periodsInYear switch { 52 => PayFrequency.Weekly, 26 => PayFrequency.Biweekly, _ => PayFrequency.Monthly },
                PeriodsInYear = periodsInYear,
                Items = itemList,
                Statutory = statutoryList,
                Tax = new ZaTaxWorking
                {
                    PeriodsInYear = periodsInYear,
                    Remuneration = itemList.Sum(i => i.Taxable),
                    MedicalCredit = medicalCreditUsed,
                    MedicalCreditUsed = medicalCreditUsed,
                    Paye = paye,
                },
                UifBase = uifCapped,
                UifCapped = uifCapped,
                OrdinaryHours = ordinaryHours,
            },
        };
    }

    /// <summary>A pay item counted in full as remuneration unless its code is one SARS never taxes, or a taxable part is given.</summary>
    public static ZaPayItem Item(string code, ZaPayItemKind kind, decimal amount, decimal? taxable = null, bool inGross = true) => new()
    {
        Code = code,
        Kind = kind,
        Name = kind.ToString(),
        Amount = amount,
        Taxable = taxable ?? (ZaIrp5Codes.IsNonTaxable(code) ? 0m : amount),
        InGross = inGross,
    };

    public static PayrollStatutoryLine Paye(decimal amount) =>
        Sars(ZaStatutoryCodes.Paye, ZaStatutoryCodes.PayeName, amount, 0m, 0m);

    /// <summary>The employee's and the employer's UIF, the same amount each.</summary>
    public static PayrollStatutoryLine Uif(decimal each, decimal capped = 0m) =>
        Sars(ZaStatutoryCodes.Uif, ZaStatutoryCodes.UifName, each, each, capped);

    public static PayrollStatutoryLine Sdl(decimal amount) =>
        Sars(ZaStatutoryCodes.Sdl, ZaStatutoryCodes.SdlName, 0m, amount, 0m);

    /// <summary>A fund line owed to the setup's fund with the id, such as "pension" in the sample company.</summary>
    public static PayrollStatutoryLine Fund(string code, string fundId, string fundName, decimal employee, decimal employer) => new()
    {
        Code = code,
        Name = code,
        AgencyId = ZaStatutoryCodes.FundAgency(fundId),
        AgencyName = fundName,
        Employee = employee,
        Employer = employer,
    };

    #region The sample company's lines

    /// <summary>The monthly pay days of design section 3, March to December 2026.</summary>
    public static readonly DateTime[] MonthlyPayDays =
    [
        new(2026, 3, 25), new(2026, 4, 24), new(2026, 5, 25), new(2026, 6, 25), new(2026, 7, 24),
        new(2026, 8, 25), new(2026, 9, 25), new(2026, 10, 23), new(2026, 11, 25), new(2026, 12, 24),
    ];

    public static Employee Find(CompanyData data, string firstName) => data.Employees.Single(e => e.Za!.FirstNames == firstName);

    /// <summary>Ayesha's ten monthly lines March to December 2026 with the December bonus, and her final pay of 29 January 2027 (design 3.5), leaving as resigned.</summary>
    public static void AyeshaToLeaving(CompanyData data)
    {
        Employee ayesha = Find(data, "Ayesha");
        foreach (DateTime payDay in MonthlyPayDays)
        {
            bool december = payDay.Month == 12;
            List<ZaPayItem> items = [Item("3601", ZaPayItemKind.Salary, 22_000m), Item("3713", ZaPayItemKind.CellPhoneAllowance, 500m)];
            if (december)
            {
                items.Add(Item("3605", ZaPayItemKind.Bonus, 22_000m));
            }

            Add(data, payDay, Line(ayesha, 12, 195m, items,
                [Paye(december ? 8_451.00m : 2_731.00m), Uif(177.12m, 17_712m), Sdl(december ? 445.00m : 225.00m)], 17_712m));
        }

        var lastDay = new DateTime(2027, 1, 29);
        Add(data, lastDay, Line(ayesha, 12, 195m,
            [Item("3601", ZaPayItemKind.Salary, 22_000m), Item("3713", ZaPayItemKind.CellPhoneAllowance, 500m), Item("3605", ZaPayItemKind.LeavePayout, 6_600m)],
            [Paye(4_447.00m), Uif(177.12m, 17_712m), Sdl(291.00m)], 17_712m));
        ayesha.EndDate = lastDay;
        ayesha.Za!.Leaving = new ZaLeaving { LastDay = lastDay, Status = "06" };
    }

    /// <summary>Sipho's monthly lines of R5,400 from March 2026, for as many months as asked.</summary>
    public static void SiphoMonths(CompanyData data, int months)
    {
        Employee sipho = Find(data, "Sipho");
        foreach (DateTime payDay in MonthlyPayDays.Take(months))
        {
            Add(data, payDay, Line(sipho, 12, 173.33m, [Item("3601", ZaPayItemKind.Salary, 5_400m)], [Uif(54.00m, 5_400m), Sdl(54.00m)], 5_400m));
        }
    }

    /// <summary>The December 2026 monthly run of design 3.1 and Lerato's five weekly runs of design 3.2.</summary>
    public static void December(CompanyData data)
    {
        Employee naledi = Find(data, "Naledi"), pieter = Find(data, "Pieter"), ayesha = Find(data, "Ayesha");
        Employee sipho = Find(data, "Sipho"), thabo = Find(data, "Thabo"), lerato = Find(data, "Lerato");

        foreach (DateTime friday in new DateTime[] { new(2026, 12, 4), new(2026, 12, 11), new(2026, 12, 18), new(2026, 12, 24), new(2026, 12, 31) })
        {
            bool sunday = friday == new DateTime(2026, 12, 18);
            List<ZaPayItem> items = [Item("3601", ZaPayItemKind.Wages, 1_280m)];
            if (sunday)
            {
                items.Add(Item("3601", ZaPayItemKind.Sunday, 320m));
            }

            decimal gross = sunday ? 1_600m : 1_280m;
            decimal each = sunday ? 16.00m : 12.80m;
            Add(data, friday, friday.AddDays(-6), friday, Line(lerato, 52, 40m, items, [Uif(each, gross), Sdl(each)], gross));
        }

        Add(data, new DateTime(2026, 12, 24),
            Line(naledi, 12, 195m,
                [
                    Item("3601", ZaPayItemKind.Salary, 65_000m),
                    Item("3701", ZaPayItemKind.TravelAllowance, 6_000m, 4_800m),
                    Item("3810", ZaPayItemKind.MedicalBenefit, 3_450m, inGross: false),
                    Item("3817", ZaPayItemKind.PensionBenefit, 4_875m, inGross: false),
                ],
                [
                    Paye(16_996.33m), Uif(177.12m, 17_712m), Sdl(683.75m),
                    Fund(ZaStatutoryCodes.Pension, "pension", "Protea Umbrella Pension Fund", 4_875m, 4_875m),
                    Fund(ZaStatutoryCodes.Medical, "medical", "Protea Medical Scheme", 3_450m, 3_450m),
                ],
                17_712m, 1_006.00m),
            Line(pieter, 12, 195m,
                [
                    Item("3601", ZaPayItemKind.Salary, 28_000m),
                    Item("3825", ZaPayItemKind.ProvidentBenefit, 1_400m, inGross: false),
                    Item("3801", ZaPayItemKind.LoanBenefit, 123.75m, inGross: false),
                ],
                [
                    Paye(1_982.38m), Uif(177.12m, 17_712m), Sdl(267.24m),
                    Fund(ZaStatutoryCodes.Provident, "provident", "Protea Umbrella Provident Fund", 1_400m, 1_400m),
                    Fund(ZaStatutoryCodes.Medical, "medical", "Protea Medical Scheme", 3_100m, 0m),
                ],
                17_712m, 1_033.05m),
            Line(ayesha, 12, 195m,
                [Item("3601", ZaPayItemKind.Salary, 22_000m), Item("3713", ZaPayItemKind.CellPhoneAllowance, 500m), Item("3605", ZaPayItemKind.Bonus, 22_000m)],
                [Paye(8_451.00m), Uif(177.12m, 17_712m), Sdl(445.00m)],
                17_712m),
            Line(sipho, 12, 173.33m, [Item("3601", ZaPayItemKind.Salary, 5_400m)], [Uif(54.00m, 5_400m), Sdl(54.00m)], 5_400m),
            Line(thabo, 12, 195m,
                [Item("3601", ZaPayItemKind.Salary, 7_200m), Item("3607", ZaPayItemKind.Overtime, 332.31m)],
                [Uif(75.32m, 7_532.31m), Sdl(75.32m)],
                7_532.31m));
    }

    #endregion

    private static PayrollStatutoryLine Sars(string code, string name, decimal employee, decimal employer, decimal wages) => new()
    {
        Code = code,
        Name = name,
        AgencyId = ZaStatutoryCodes.SarsAgency,
        AgencyName = ZaStatutoryCodes.SarsName,
        Employee = employee,
        Employer = employer,
        Wages = wages,
    };
}
