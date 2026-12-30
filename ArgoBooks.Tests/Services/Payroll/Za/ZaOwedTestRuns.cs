using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Fynbos Bakery's pay runs made by hand with the figures of design 3.1, 3.2 and Z12, for tests of what payroll owes and declares that must not depend on the pay engine.</summary>
internal static class ZaOwedTestRuns
{
    public static readonly Func<DateTime, ZaPayrollRateTable?> EditionFor = ZaPayrollRateService.Shared.GetForDate;

    public static readonly DateTime December = new(2026, 12, 1);

    public static readonly DateTime MonthlyPayDate = new(2026, 12, 24);

    public static readonly DateTime NewYearWeek = new(2026, 12, 31);

    public const string Pension = "fund:pension";
    public const string Provident = "fund:provident";
    public const string Medical = "fund:medical";

    /// <summary>The sample company with December 2026's six runs approved, each with its statutory lines and the ETI lines of design 3.1 and 3.2.</summary>
    public static CompanyData DecemberCompany()
    {
        CompanyData data = ZaSampleStaff.Company();
        string naledi = Find(data, "Naledi").Id;
        foreach (PayRun run in DecemberDrafts(data))
        {
            if (IsMonthly(run))
            {
                AddEti(run.Lines.Single(l => l.EmployeeId == naledi), -3_000.00m);
            }
            else if (run.PayDate == NewYearWeek)
            {
                AddEti(run.Lines.Single(), 915.00m);
            }

            Approve(data, run);
        }

        return data;
    }

    /// <summary>December's runs as drafts in the order they are approved (the weekly run of 24 December before the monthly one), with every statutory line but ETI.</summary>
    public static List<PayRun> DecemberDrafts(CompanyData data)
    {
        Employee naledi = Find(data, "Naledi"), pieter = Find(data, "Pieter"), ayesha = Find(data, "Ayesha"),
            sipho = Find(data, "Sipho"), thabo = Find(data, "Thabo"), lerato = Find(data, "Lerato");

        PayRun Weekly(DateTime payDate, DateTime nominal, decimal pay)
        {
            decimal uif = pay / 100m;
            return Run(payDate, nominal.AddDays(-6), nominal,
                Line(lerato, PayFrequency.Weekly, pay, pay - uif, pay, 40m,
                    Sars(ZaStatutoryCodes.Uif, uif, uif, pay), Sars(ZaStatutoryCodes.Sdl, 0m, uif, pay)));
        }

        PayRun monthly = Run(MonthlyPayDate, December, new DateTime(2026, 12, 31),
            Line(naledi, PayFrequency.Monthly, 71_000.00m, 45_501.55m, 78_125.00m, 195m,
                Sars(ZaStatutoryCodes.Paye, 16_996.33m, 0m, 68_375.00m),
                Sars(ZaStatutoryCodes.Uif, 177.12m, 177.12m, 17_712.00m),
                Sars(ZaStatutoryCodes.Sdl, 0m, 683.75m, 68_375.00m),
                Fund(data, "pension", ZaStatutoryCodes.Pension, 4_875.00m, 4_875.00m, 65_000.00m),
                Fund(data, "medical", ZaStatutoryCodes.Medical, 3_450.00m, 3_450.00m, 0m)),
            Line(pieter, PayFrequency.Monthly, 28_000.00m, 20_340.50m, 29_523.75m, 195m,
                Sars(ZaStatutoryCodes.Paye, 1_982.38m, 0m, 26_723.75m),
                Sars(ZaStatutoryCodes.Uif, 177.12m, 177.12m, 17_712.00m),
                Sars(ZaStatutoryCodes.Sdl, 0m, 267.24m, 26_723.75m),
                Fund(data, "provident", ZaStatutoryCodes.Provident, 1_400.00m, 1_400.00m, 28_000.00m),
                Fund(data, "medical", ZaStatutoryCodes.Medical, 3_100.00m, 0m, 0m)),
            Line(ayesha, PayFrequency.Monthly, 44_500.00m, 35_871.88m, 44_500.00m, 195m,
                Sars(ZaStatutoryCodes.Paye, 8_451.00m, 0m, 44_500.00m),
                Sars(ZaStatutoryCodes.Uif, 177.12m, 177.12m, 17_712.00m),
                Sars(ZaStatutoryCodes.Sdl, 0m, 445.00m, 44_500.00m)),
            Line(sipho, PayFrequency.Monthly, 5_400.00m, 5_346.00m, 5_400.00m, 173.33m,
                Sars(ZaStatutoryCodes.Uif, 54.00m, 54.00m, 5_400.00m),
                Sars(ZaStatutoryCodes.Sdl, 0m, 54.00m, 5_400.00m)),
            Line(thabo, PayFrequency.Monthly, 7_532.31m, 7_456.99m, 7_532.31m, 195m,
                Sars(ZaStatutoryCodes.Uif, 75.32m, 75.32m, 7_532.31m),
                Sars(ZaStatutoryCodes.Sdl, 0m, 75.32m, 7_532.31m)));
        monthly.Lines.Single(l => l.EmployeeId == pieter.Id).Za!.Recoveries.Add(new ZaRecovery { Code = ZaRecovery.LoanCode, LoanId = "LOAN-001", Name = "Staff loan", Amount = 1_000.00m });

        return
        [
            Weekly(new DateTime(2026, 12, 4), new DateTime(2026, 12, 4), 1_280.00m),
            Weekly(new DateTime(2026, 12, 11), new DateTime(2026, 12, 11), 1_280.00m),
            Weekly(new DateTime(2026, 12, 18), new DateTime(2026, 12, 18), 1_600.00m),
            Weekly(new DateTime(2026, 12, 24), new DateTime(2026, 12, 25), 1_280.00m),
            monthly,
            Weekly(NewYearWeek, new DateTime(2027, 1, 1), 1_280.00m),
        ];
    }

    /// <summary>The interim reconciliation's months, March to August 2026, with each month's PAYE, SDL, UIF and ETI of design Z12 on Naledi's line, the pay the ETI is worked from on Sipho's, Thabo's and Lerato's, and each month's payment to SARS on the 4th of the next month.</summary>
    public static CompanyData InterimCompany()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee naledi = Find(data, "Naledi"), sipho = Find(data, "Sipho"), thabo = Find(data, "Thabo"), lerato = Find(data, "Lerato");
        (DateTime PayDate, decimal Paye, decimal Sdl, decimal Uif, decimal Eti, decimal Paid)[] months =
        [
            (new DateTime(2026, 3, 25), 21_722.87m, 1_302.49m, 1_314.72m, 1_725.00m, 22_615.08m),
            (new DateTime(2026, 4, 24), 21_721.19m, 1_302.43m, 1_314.72m, 1_725.00m, 22_613.34m),
            (new DateTime(2026, 5, 25), 21_719.51m, 1_302.36m, 1_314.72m, 1_725.00m, 22_611.59m),
            (new DateTime(2026, 6, 25), 21_719.13m, 1_302.35m, 1_314.72m, 1_725.00m, 22_611.20m),
            (new DateTime(2026, 7, 24), 21_717.40m, 1_366.28m, 1_442.72m, 2_550.00m, 21_976.40m),
            (new DateTime(2026, 8, 25), 21_715.66m, 1_353.42m, 1_417.12m, 3_112.50m, 21_373.70m),
        ];

        foreach ((DateTime payDate, decimal paye, decimal sdl, decimal uif, decimal eti, decimal paid) in months)
        {
            DateTime first = new(payDate.Year, payDate.Month, 1);
            Approve(data, Run(payDate, first, first.AddMonths(1).AddDays(-1),
                Line(naledi, PayFrequency.Monthly, 71_000.00m, 0m, 78_125.00m, 195m,
                    Sars(ZaStatutoryCodes.Paye, paye, 0m, 0m),
                    Sars(ZaStatutoryCodes.Uif, uif / 2m, uif / 2m, 0m),
                    Sars(ZaStatutoryCodes.Sdl, 0m, sdl, 0m),
                    Sars(ZaStatutoryCodes.Eti, 0m, -eti, 0m)),
                Line(sipho, PayFrequency.Monthly, 5_400.00m, 5_400.00m, 5_400.00m, 173.33m),
                Line(thabo, PayFrequency.Monthly, 7_200.00m, 7_200.00m, 7_200.00m, 195m)));
            Pay(data, ZaStatutoryCodes.SarsAgency, first, first.AddMonths(1).AddDays(3), paid);
        }

        for (DateTime friday = new(2026, 7, 3); friday <= new DateTime(2026, 8, 28); friday = friday.AddDays(7))
        {
            Approve(data, Run(friday, friday.AddDays(-6), friday, Line(lerato, PayFrequency.Weekly, 1_280.00m, 1_280.00m, 1_280.00m, 40m)));
        }

        return data;
    }

    public static Employee Find(CompanyData data, string firstName) => data.Employees.Single(e => e.Za!.FirstNames == firstName);

    public static bool IsMonthly(PayRun run) => run.Lines[0].Za!.Frequency == PayFrequency.Monthly;

    /// <summary>The approved runs paid in December 2026.</summary>
    public static List<PayRun> DecemberRuns(CompanyData data) =>
        data.PayRuns.Where(r => r.Status == PayRunStatus.Approved && r.PayDate.Year == 2026 && r.PayDate.Month == 12).ToList();

    public static PayRun Approve(CompanyData data, PayRun run)
    {
        run.Status = PayRunStatus.Approved;
        run.ApprovedAt = run.PayDate;
        data.PayRuns.Add(run);
        return run;
    }

    /// <summary>Voids the run with a reversal whose South African figures are the run's negated, as the payroll service's void writes it.</summary>
    public static PayRun Void(CompanyData data, PayRun run)
    {
        run.Status = PayRunStatus.Void;
        var reversal = new PayRun
        {
            Id = run.Id + "-R",
            PayDate = run.PayDate,
            PeriodStart = run.PeriodStart,
            PeriodEnd = run.PeriodEnd,
            VoidsPayRunId = run.Id,
            Lines = run.Lines.Select(l => new PayRunLine
            {
                EmployeeId = l.EmployeeId,
                EmployeeName = l.EmployeeName,
                GrossPay = -l.GrossPay,
                NetPay = -l.NetPay,
                Za = new ZaPayLine
                {
                    Frequency = l.Za!.Frequency,
                    PeriodsInYear = l.Za.PeriodsInYear,
                    TaxYear = l.Za.TaxYear,
                    Tax = l.Za.Tax with { Remuneration = -l.Za.Tax.Remuneration, Paye = -l.Za.Tax.Paye },
                    OrdinaryHours = -l.Za.OrdinaryHours,
                    Statutory = l.Za.Statutory.Select(s => s.Negated()).ToList(),
                },
            }).ToList(),
        };
        return Approve(data, reversal);
    }

    public static PayrollStatutoryLine Sars(string code, decimal employee, decimal employer, decimal wages) => new()
    {
        Code = code,
        Name = code switch
        {
            ZaStatutoryCodes.Paye => ZaStatutoryCodes.PayeName,
            ZaStatutoryCodes.Uif => ZaStatutoryCodes.UifName,
            ZaStatutoryCodes.Sdl => ZaStatutoryCodes.SdlName,
            _ => ZaStatutoryCodes.EtiName,
        },
        AgencyId = ZaStatutoryCodes.SarsAgency,
        AgencyName = ZaStatutoryCodes.SarsName,
        Employee = employee,
        Employer = employer,
        Wages = wages,
    };

    private static PayrollStatutoryLine Fund(CompanyData data, string fundId, string code, decimal employee, decimal employer, decimal wages) => new()
    {
        Code = code,
        Name = code == ZaStatutoryCodes.Medical ? ZaStatutoryCodes.MedicalName : code == ZaStatutoryCodes.Pension ? ZaStatutoryCodes.PensionName : ZaStatutoryCodes.ProvidentName,
        AgencyId = ZaStatutoryCodes.FundAgency(fundId),
        AgencyName = data.Settings.Company.ZaPayroll!.Fund(fundId)!.Name,
        Employee = employee,
        Employer = employer,
        Wages = wages,
    };

    private static void AddEti(PayRunLine line, decimal employer) =>
        line.Za!.Statutory.Insert(Math.Min(3, line.Za.Statutory.Count), Sars(ZaStatutoryCodes.Eti, 0m, employer, 0m));

    private static PayRun Run(DateTime payDate, DateTime start, DateTime end, params PayRunLine[] lines) => new()
    {
        Id = $"PR-{payDate:yyyyMMdd}-{(lines[0].Za!.Frequency == PayFrequency.Weekly ? "W" : "M")}",
        PayDate = payDate,
        PeriodStart = start,
        PeriodEnd = end,
        RateEditionId = "ZA-2027",
        Lines = [.. lines],
    };

    private static PayRunLine Line(Employee employee, PayFrequency frequency, decimal gross, decimal net, decimal remuneration, decimal hours,
        params PayrollStatutoryLine[] statutory) => new()
    {
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        PayPeriodsPerYear = frequency == PayFrequency.Weekly ? 52 : 12,
        GrossPay = gross,
        NetPay = net,
        Za = new ZaPayLine
        {
            Frequency = frequency,
            PeriodsInYear = frequency == PayFrequency.Weekly ? 52 : 12,
            TaxYear = 2027,
            Tax = new ZaTaxWorking { Remuneration = remuneration, Paye = statutory.Where(s => s.Code == ZaStatutoryCodes.Paye).Sum(s => s.Employee) },
            OrdinaryHours = hours,
            Statutory = [.. statutory],
        },
    };

    private static void Pay(CompanyData data, string agencyId, DateTime month, DateTime paidOn, decimal amount)
    {
        var expense = new Expense { Id = $"EXP-{paidOn:yyyyMMdd}-{agencyId}", Date = paidOn, Description = "Payroll remittance - SARS", Total = amount, Amount = amount };
        data.Expenses.Add(expense);
        foreach (PayRun run in data.PayRuns.Where(r => r.PayDate.Year == month.Year && r.PayDate.Month == month.Month))
        {
            (run.ZaRemittanceExpenseIds ??= [])[agencyId] = expense.Id;
        }

        (data.ZaPayrollFilings ??= new ZaPayrollFilingRecords()).Payments.Add(new PayrollPayment
        {
            Id = "PAY-" + expense.Id,
            AgencyId = agencyId,
            PeriodStart = month,
            PeriodEnd = month.AddMonths(1).AddDays(-1),
            PaidOn = paidOn,
            Amount = amount,
            ExpenseId = expense.Id,
        });
    }
}
