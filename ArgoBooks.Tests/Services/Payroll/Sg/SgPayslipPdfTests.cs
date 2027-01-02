using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Sg.SgSampleStaff;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The Singapore payslip (design P7) for the sample bakery's December 2026, worked out by the pay engine, and MOM's own itemised payslip sample.</summary>
public class SgPayslipPdfTests
{
    private static readonly SgPayrollEngine Engine = new();

    // Works out a run the way the pay run service does, each line from the employee's earlier lines this year.
    private static PayRun Work(IReadOnlyList<Employee> staff, DateTime wageMonth, DateTime payDate, IReadOnlyList<PayRun> before,
        Action<PayRunLine>? enter = null, SgPayrollSetup? setup = null)
    {
        SgPayrollRateTable rates = SgSampleStaff.Rates(wageMonth.Year);
        var run = new PayRun
        {
            Id = $"RUN-{wageMonth:yyyyMM}",
            PayDate = payDate,
            PeriodStart = wageMonth,
            PeriodEnd = wageMonth.AddMonths(1).AddDays(-1),
            RateEditionId = rates.EditionId,
            Status = PayRunStatus.Approved,
        };
        List<PayRunLine> earlier = [.. before.SelectMany(r => r.Lines)];
        foreach (Employee employee in staff)
        {
            PayRunLine line = Line(employee);
            enter?.Invoke(line);
            var input = new SgPayInput(employee, line, payDate, wageMonth, rates, [.. earlier.Where(l => l.EmployeeId == employee.Id)])
            {
                Setup = setup ?? Setup(),
            };
            SgPayResult result = Engine.Calculate(input);
            line.GrossPay = result.GrossPay;
            line.NetPay = result.NetPay;
            line.Sg = result.Sg;
            run.Lines.Add(line);
        }

        Engine.SettleRun(run, [], rates);
        return run;
    }

    private static (CompanyData Data, PayRun December) SampleDecember()
    {
        CompanyData data = Company();
        PayRun october = Work(data.Employees, October, OctoberPayDate, []);
        PayRun november = Work(data.Employees, November, NovemberPayDate, [october]);
        PayRun december = Work(data.Employees, December, DecemberPayDate, [october, november], EnterDecember);
        data.PayRuns.AddRange([october, november, december]);
        return (data, december);
    }

    private static IReadOnlyList<string> Payslip(string employeeId)
    {
        (CompanyData data, PayRun december) = SampleDecember();
        return SgPayslipPdfRenderer.Lines(data, december, december.Lines.Single(l => l.EmployeeId == employeeId));
    }

    [Fact]
    public void NurulsDecemberPayslipHasEveryLineOfTheDesign()
    {
        IReadOnlyList<string> lines = Payslip(NurulId);

        Assert.Equal(
        [
            "Kampong Glam Bakehouse Pte. Ltd.",
            "45 Bussorah Street, Singapore 199463",
            "PAYSLIP | December 2026",
            "Employee | Nurul Huda binte Ismail",
            "NRIC | S****567C",
            "Designation | Baker",
            "Pay period | 01-12-2026 to 31-12-2026",
            "Date of payment | 31-12-2026",
            "Paid by | Bank deposit, OCBC ···4501",
            "(A) | Basic pay | 3,200.00",
            "(B) | Allowances | 150.00",
            "Transport allowance | 150.00",
            "(C) | Gross pay (A + B) | 3,350.00",
            "(D) | Deductions | 1,332.00",
            "Employee's CPF | 1,310.00",
            "MBMF | 22.00",
            "(E) | Overtime | 0.00",
            "(F) | Other additional payments | 3,200.00",
            "Annual wage supplement | 3,200.00",
            "NET PAY (C − D + E + F) | S$5,218.00",
            "Employer's CPF contribution | 1,114.00",
            "Itemised payslip under the Employment Act. Rates SG-2026.",
        ], lines);
        Assert.DoesNotContain(lines, l => l.Contains("S8834567C"));
    }

    [Fact]
    public void ArjunsPayslipShowsTheOvertimeHoursAndPeriod()
    {
        IReadOnlyList<string> lines = Payslip(ArjunId);

        Assert.Contains("(E) | Overtime | 188.90", lines);
        Assert.Contains("Overtime hours 10 · Overtime period 01-12-2026 to 31-12-2026", lines);
        Assert.Contains("(F) | Other additional payments | 2,400.00", lines);
        Assert.Contains("Employee's CPF | 623.00", lines);
        Assert.Contains("SINDA | 9.00", lines);
        Assert.Contains("NET PAY (C − D + E + F) | S$4,356.90", lines);
        Assert.Contains("Employer's CPF contribution | 624.00", lines);
    }

    [Fact]
    public void AnHourlyEmployeesBasicPayShowsTheHoursAndRate()
    {
        IReadOnlyList<string> lines = Payslip(DanielId);

        Assert.Contains("(A) | Basic pay: 96 hours × 12.50 | 1,200.00", lines);
        Assert.Contains("NET PAY (C − D + E + F) | S$956.00", lines);
    }

    [Fact]
    public void AnHourlyPayslipPrintedAgainKeepsTheRateTheRunPaid()
    {
        (CompanyData data, PayRun december) = SampleDecember();
        Employee daniel = data.Employees.Single(e => e.Id == DanielId);
        daniel.PayRate = 13.00m;

        IReadOnlyList<string> lines = SgPayslipPdfRenderer.Lines(data, december, december.Lines.Single(l => l.EmployeeId == DanielId));
        Assert.Contains("(A) | Basic pay: 96 hours × 12.50 | 1,200.00", lines);

        daniel.PayType = PayType.Salary;
        lines = SgPayslipPdfRenderer.Lines(data, december, december.Lines.Single(l => l.EmployeeId == DanielId));
        Assert.Contains("(A) | Basic pay: 96 hours × 12.50 | 1,200.00", lines);
    }

    [Fact]
    public void AForeignersPayslipMasksTheFinAndPutsRestDayPayUnderOtherPayments()
    {
        IReadOnlyList<string> lines = Payslip(RizalId);

        Assert.Contains("FIN | G****456T", lines);
        Assert.Contains("(E) | Overtime | 283.20", lines);
        Assert.Contains("(F) | Other additional payments | 138.46", lines);
        Assert.Contains("Rest day pay | 138.46", lines);
        Assert.Contains("(D) | Deductions | 6.50", lines);
        Assert.Contains("NET PAY (C − D + E + F) | S$2,215.16", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("Employer's CPF", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("G5123456T"));
    }

    [Fact]
    public void MomsItemisedPayslipSample()
    {
        // MOM's Tan Ah Kow in September: basic 2,000, transport 300, a 200 uniform allowance this month, 5 hours overtime, a 3,000 bonus and a 200 advance.
        var tan = new Employee
        {
            Id = "MOM-1",
            Name = "Tan Ah Kow",
            StartDate = new DateTime(2020, 1, 1),
            Sg = new SgEmployee
            {
                IdNumber = "S1234567D",
                Citizenship = SgCitizenship.Citizen,
                DateOfBirth = new DateTime(1990, 1, 15),
                Race = SgRace.Chinese,
                Funds = [new SgFundChoice { Fund = SgFund.Cdac, Mode = SgFundMode.OptedOut }],
                Salaries = [Salary(new DateTime(2020, 1, 1), ("basic", 2_000m), ("transport", 300m))],
            },
        };
        SgPayrollSetup setup = Setup();
        setup.PayItems.Add(new SgPayItem
        {
            Id = "uniform", Name = "Uniform", Role = SgItemRole.Custom, PaidAs = SgPaidAs.OneOff, Cpf = SgCpfWage.Ordinary, Ir8aBox = SgIr8aBox.Allowances,
        });
        var data = new CompanyData();
        data.Settings.Company.Name = "ABC Pte Ltd";
        data.Employees.Add(tan);

        PayRun september = Work([tan], new DateTime(2026, 9, 1), new DateTime(2026, 9, 30), [], line =>
        {
            line.Sg!.OvertimeHours = 5m;
            line.Sg.OneOffs.Add(new SgEarning { ItemId = "uniform", Amount = 200m });
            line.Sg.OneOffs.Add(new SgEarning { ItemId = "bonus", Amount = 3_000m });
            line.Sg.Deductions.Add(new SgDeduction { Kind = SgDeductionKind.Advance, Name = "Advanced loan", Amount = 200m });
        }, setup);
        IReadOnlyList<string> lines = SgPayslipPdfRenderer.Lines(data, september, september.Lines.Single());

        Assert.Contains("(A) | Basic pay | 2,000.00", lines);
        Assert.Contains("(B) | Allowances | 500.00", lines);
        Assert.Contains("Transport allowance | 300.00", lines);
        Assert.Contains("Uniform | 200.00", lines);
        Assert.Contains("(C) | Gross pay (A + B) | 2,500.00", lines);
        Assert.Contains("(D) | Deductions | 1,315.00", lines);
        Assert.Contains("Employee's CPF | 1,115.00", lines);
        Assert.Contains("Advanced loan | 200.00", lines);
        Assert.Contains("(E) | Overtime | 78.70", lines);
        Assert.Contains("Overtime hours 5 · Overtime period 01-09-2026 to 30-09-2026", lines);
        Assert.Contains("(F) | Other additional payments | 3,000.00", lines);
        Assert.Contains("Bonus | 3,000.00", lines);
        Assert.Contains("NET PAY (C − D + E + F) | S$4,263.70", lines);
        Assert.Contains("Employer's CPF contribution | 949.00", lines);
    }

    [Fact]
    public void AHeldLineSaysItIsHeldForTaxClearance()
    {
        (CompanyData data, PayRun december) = SampleDecember();
        PayRunLine rizal = december.Lines.Single(l => l.EmployeeId == RizalId);
        rizal.Sg!.HeldForTaxClearance = true;

        IReadOnlyList<string> lines = SgPayslipPdfRenderer.Lines(data, december, rizal);

        Assert.Contains("Held for tax clearance (Form IR21). Paid when IRAS releases it.", lines);
        Assert.DoesNotContain(SgPayslipPdfRenderer.Lines(data, december, december.Lines.Single(l => l.EmployeeId == NurulId)),
            l => l.StartsWith("Held for tax clearance", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryLabelGoesThroughTheTranslations()
    {
        (CompanyData data, PayRun december) = SampleDecember();

        IReadOnlyList<string> lines = SgPayslipPdfRenderer.Lines(data, december, december.Lines.Single(l => l.EmployeeId == NurulId), new Bracketed());

        Assert.Contains("[PAYSLIP] | December 2026", lines);
        Assert.Contains("[Pay period] | [01-12-2026 to 31-12-2026]", lines);
        Assert.Contains("(C) | [Gross pay (A + B)] | 3,350.00", lines);
        Assert.Contains("[Employee's CPF] | 1,310.00", lines);
        Assert.Contains("[NET PAY (C − D + E + F)] | S$5,218.00", lines);
        Assert.Contains("[Paid by] | [Bank deposit], OCBC ···4501", lines);
        Assert.Contains("[Itemised payslip under the Employment Act. Rates SG-2026.]", lines);
    }

    [Fact]
    public void ThePayslipRendersAsAOnePagePdf()
    {
        (CompanyData data, PayRun december) = SampleDecember();

        byte[] pdf = SgPayslipPdfRenderer.Render(data, december, december.Lines.Single(l => l.EmployeeId == ArjunId));

        string text = Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF", text);
        Assert.Equal("1", Regex.Match(text, @"/Type\s*/Pages\b.*?/Count\s+(\d+)", RegexOptions.Singleline).Groups[1].Value);
    }

    /// <summary>Puts every string it is given in brackets, so a test can see which ones were translated.</summary>
    private sealed class Bracketed : ITranslationProvider
    {
        public string Translate(string text) => $"[{text}]";
    }
}
