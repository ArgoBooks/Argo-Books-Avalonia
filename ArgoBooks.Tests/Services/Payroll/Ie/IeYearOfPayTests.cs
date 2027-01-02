using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// Whole years of 2027 pay through the real service and built-in edition: research cases T19 and T20, the October PRSI rates and week 53.
public class IeYearOfPayTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-year-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IePayrollService Service() => new(rates: new IePayrollRateService(new UsCachePlatformService(_cache)));

    private static IEnumerable<DateTime> LastFridays()
    {
        for (var month = 1; month <= 12; month++)
        {
            DateTime day = new DateTime(2027, month, 1).AddMonths(1).AddDays(-1);
            while (day.DayOfWeek != DayOfWeek.Friday)
                day = day.AddDays(-1);
            yield return day;
        }
    }

    private static IEnumerable<DateTime> Fridays() => Enumerable.Range(0, 53).Select(w => new DateTime(2027, 1, 1).AddDays(7 * w));

    private static CompanyData CompanyWith(params Employee[] employees)
    {
        CompanyData data = IeSampleCompany.Company();
        data.Employees.Clear();
        data.Employees.AddRange(employees);
        return data;
    }

    private static Employee Monthly(string id, string first, PayType type, decimal rate)
    {
        var employee = new Employee
        {
            Id = id,
            Name = first + " Example",
            PayType = type,
            PayFrequency = PayFrequency.Monthly,
            PayRate = rate,
            StartDate = new DateTime(2020, 3, 2),
            Province = string.Empty,
            Ie = new IeEmployee
            {
                FirstName = first,
                FamilyName = "Example",
                Ppsn = "0000003F",
                EmploymentId = "11",
                DateOfBirth = new DateTime(1990, 5, 1),
                Salaries = [new IeSalary { From = new DateTime(2020, 3, 2), Amount = rate }],
            },
        };
        employee.Ie.Rpn = IeSampleCompany.Rpn("1", employee.Ie.Ppsn, employee.Ie.EmploymentId);
        return employee;
    }

    private (List<PayRun> Runs, List<IReadOnlyList<IeNote>> Notes) PayTheYear(CompanyData data, decimal hours = 0m)
    {
        IePayrollService service = Service();
        var runs = new List<PayRun>();
        var notes = new List<IReadOnlyList<IeNote>>();
        foreach (DateTime payDate in LastFridays())
        {
            PayRun run = service.CreateDraft(data, PayFrequency.Monthly, payDate)!;
            if (hours != 0m)
            {
                run.Lines.ForEach(l => l.Ie!.Hours = hours);
                service.Recalculate(data, run);
            }

            notes.Add(service.Notes);
            runs.Add(IeSampleCompany.Approve(service, data, run));
        }

        return (runs, notes);
    }

    [Fact]
    public void T19AMinimumWageWorkerOn39HoursAWeekPaysWhatTheBudgetSays()
    {
        CompanyData data = CompanyWith(Monthly("EMP-T19", "Timmy", PayType.Hourly, 14.94m));

        (List<PayRun> runs, _) = PayTheYear(data, hours: 169m);

        List<IePayLine> lines = [.. runs.Select(r => r.Lines.Single().Ie!)];
        Assert.All(lines, l => Assert.Equal(2_524.86m, l.GrossPay));
        Assert.Equal(30_298.32m, lines.Sum(l => l.GrossPay));
        Assert.Equal(1_810m, Math.Round(lines.Sum(l => l.Tax.Tax)));
        Assert.Equal(1_329m, Math.Round(lines.Sum(l => l.Prsi.Employee)));
        Assert.Equal(426m, Math.Round(lines.Sum(l => l.Usc.Usc)));
        Assert.Equal(26_734m, Math.Round(lines.Sum(l => l.NetPay)));
    }

    [Fact]
    public void T20FiftyThousandAYearPaysWhatTheBudgetSaysWithPrsiUpInOctober()
    {
        CompanyData data = CompanyWith(Monthly("EMP-T20", "Tara", PayType.Salary, 50_000m));

        (List<PayRun> runs, List<IReadOnlyList<IeNote>> notes) = PayTheYear(data);

        List<IePayLine> lines = [.. runs.Select(r => r.Lines.Single().Ie!)];
        Assert.Equal(6_450m, Math.Round(lines.Sum(l => l.Tax.Tax)));
        Assert.Equal(2_194m, Math.Round(lines.Sum(l => l.Prsi.Employee)));
        Assert.Equal(1_017m, Math.Round(lines.Sum(l => l.Usc.Usc)));
        Assert.All(lines.Take(9), l => Assert.Equal(181.25m, l.Prsi.Employee));
        Assert.All(lines.Skip(9), l => Assert.Equal(187.50m, l.Prsi.Employee));
        Assert.Equal("2027-10", lines[9].Prsi.RatePeriodId);

        // Only the first run paid on or after 1 October tells about the new rates.
        Assert.Equal(new[] { 9 }, notes.Select((n, i) => (n, i)).Where(x => x.n.Any(n => n.Kind == IeNoteKind.PrsiRateChange)).Select(x => x.i));
        Assert.Equal("2027-10", notes[9].Single(n => n.Kind == IeNoteKind.PrsiRateChange).Detail);
    }

    [Fact]
    public void Week53OnFridayThe31stGivesSiobhanAnExtraWeekOnTheWeekOneBasis()
    {
        CompanyData data = IeSampleCompany.Company();
        data.Employees.RemoveAll(e => e.Id != IeSampleCompany.SiobhanId);
        IePayrollService service = Service();
        var runs = new List<PayRun>();
        var notes = new List<IReadOnlyList<IeNote>>();
        foreach (DateTime payDate in Fridays())
        {
            if (payDate == new DateTime(2027, 12, 31))
            {
                Employee ciara = Starter();
                data.Employees.Add(ciara);
            }

            PayRun run = service.CreateDraft(data, PayFrequency.Weekly, payDate)!;
            notes.Add(service.Notes);
            runs.Add(IeSampleCompany.Approve(service, data, run));
        }

        IePayLine week52 = runs[51].Lines.Single().Ie!;
        Assert.Equal((IeTaxBasis.Cumulative, 52, false), (week52.Basis, week52.PeriodNumber, week52.IsWeek53));

        IePayLine week53 = runs[52].Lines.Single(l => l.EmployeeId == IeSampleCompany.SiobhanId).Ie!;
        Assert.Equal((IeTaxBasis.Week1, 53, 53, true), (week53.Basis, week53.PeriodNumber, week53.PeriodsInYear, week53.IsWeek53));
        Assert.Equal((48.26m, 10.21m, 29.25m, 75.08m), (week53.Tax.Tax, week53.Usc.Usc, week53.Prsi.Employee, week53.Prsi.Employer));
        Assert.Equal("WEEKLY-2027-W53", week53.PayrollRunReference);
        Assert.Contains(notes[52], n => n.Kind == IeNoteKind.Week53);
        Assert.DoesNotContain(notes[51], n => n.Kind == IeNoteKind.Week53);

        // Someone who started after the year's first pay day gets no week 53.
        IePayLine starter = runs[52].Lines.Single(l => l.EmployeeId == "EMP-CIARA").Ie!;
        Assert.Equal((IeTaxBasis.Cumulative, false, 53), (starter.Basis, starter.IsWeek53, starter.PeriodNumber));

        // The weekly payroll's first run on or after 1 October is the one that tells about the new PRSI rates.
        int october = runs.FindIndex(r => r.PayDate == new DateTime(2027, 10, 1));
        Assert.Equal((28.28m, 29.25m), (runs[october - 1].Lines.Single().Ie!.Prsi.Employee, runs[october].Lines.Single().Ie!.Prsi.Employee));
        Assert.Equal(new[] { october }, notes.Select((n, i) => (n, i)).Where(x => x.n.Any(n => n.Kind == IeNoteKind.PrsiRateChange)).Select(x => x.i));
    }

    [Fact]
    public void APayDayChangedThisYearRulesOutWeek53()
    {
        CompanyData data = IeSampleCompany.Company();
        data.Employees.RemoveAll(e => e.Id != IeSampleCompany.SiobhanId);
        var thursday = new DateTime(2027, 6, 3);
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-OLD",
            PayDate = thursday,
            PeriodStart = thursday.AddDays(-6),
            PeriodEnd = thursday,
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { EmployeeId = IeSampleCompany.SiobhanId, Ie = new IePayLine { Frequency = PayFrequency.Weekly, TaxYear = 2027, PeriodNumber = 22, WeekNumber = 22 } }],
        });

        PayRun run = Service().CreateDraft(data, PayFrequency.Weekly, new DateTime(2027, 12, 31))!;

        IePayLine line = run.Lines.Single().Ie!;
        Assert.Equal((false, IeTaxBasis.Cumulative), (line.IsWeek53, line.Basis));
    }

    private static Employee Starter()
    {
        var start = new DateTime(2027, 1, 4);
        var ciara = new Employee
        {
            Id = "EMP-CIARA",
            Name = "Ciara Example",
            PayType = PayType.Salary,
            PayFrequency = PayFrequency.Weekly,
            PayRate = 33_800m,
            StartDate = start,
            Province = string.Empty,
            Ie = new IeEmployee
            {
                FirstName = "Ciara",
                FamilyName = "Example",
                Ppsn = "0000002D",
                EmploymentId = "12",
                Salaries = [new IeSalary { From = start, Amount = 33_800m }],
            },
        };
        ciara.Ie.Rpn = IeSampleCompany.Rpn("1", ciara.Ie.Ppsn, ciara.Ie.EmploymentId);
        return ciara;
    }
}
