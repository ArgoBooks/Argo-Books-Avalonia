using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.Services.Payroll.Us;
using Xunit;

namespace ArgoBooks.Tests.Services;

// The runs use the repo's 2027 federal figures and a fake Ohio charging a flat 3%.
public class UsFormFiguresTests
{
    private const int Year = 2027;

    private static readonly UsPayrollRateService Rates = UsTestPayroll.Rates();

    private static Employee Worker(string id, string name, params UsDeduction[] deductions) => new()
    {
        Id = id,
        Name = name,
        Province = "OH",
        PayType = PayType.Salary,
        PayRate = 52_000m,
        PayFrequency = PayFrequency.Biweekly,
        Address = new() { Street = "1 High Street", City = "Columbus", State = "OH", ZipCode = "43215" },
        Us = new UsEmployee { Ssn = "123456789", Deductions = [.. deductions] },
    };

    private static UsDeduction FlatDeduction(UsDeductionKind kind, decimal amount) => new() { Kind = kind, Amount = amount };

    private static CompanyData Company(params Employee[] employees)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Buckeye Bakery";
        data.Settings.Company.Country = "United States";
        data.Settings.Company.Ein = "123456789";
        data.Settings.Company.Address = "200 Front Street";
        data.Settings.Company.City = "Columbus";
        data.Settings.Company.ProvinceState = "OH";
        data.Settings.Company.PostalCode = "43215";
        data.Settings.Company.UsPayroll = new UsPayrollSetup
        {
            States = [new UsStateAccount { State = "OH", WithholdingAccountNumber = "51-123456" }],
        };
        data.Employees.AddRange(employees);
        return data;
    }

    private static PayRun Approve(CompanyData data, DateTime payDate)
    {
        var service = UsTestPayroll.Service(Rates);
        var run = service.CreateDraft(data, payDate, payDate.AddDays(-13), payDate)!;
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);
        return run;
    }

    private static decimal Line(IReadOnlyList<UsFormLine> lines, string line) => lines.Single(l => l.Line == line).Amount;

    [Fact]
    public void W2Box1ExcludesPreTaxDeductions()
    {
        var data = Company(Worker("EMP-001", "Casey Jones", FlatDeduction(UsDeductionKind.Traditional401k, 100m)));
        Approve(data, new DateTime(Year, 1, 15));

        var w2 = Assert.Single(UsFormFigures.W2s(data, Year, Rates));

        Assert.Equal(1900m, w2.Box1);
        Assert.Equal(2000m, w2.Box3);
        Assert.Equal(2000m, w2.Box5);
        Assert.Equal(("D", 100m), Assert.Single(w2.Box12));
        Assert.Equal(1900m, Assert.Single(w2.States).Wages);
        Assert.Equal("51-123456", w2.States[0].EmployerStateId);
    }

    [Fact]
    public void Form941Line2SumsQuarterWages()
    {
        var data = Company(Worker("EMP-001", "Casey Jones", FlatDeduction(UsDeductionKind.Traditional401k, 100m)));
        Approve(data, new DateTime(Year, 1, 15));
        Approve(data, new DateTime(Year, 3, 26));
        Approve(data, new DateTime(Year, 4, 9));

        var q1 = UsFormFigures.Form941(data, Year, 1, Rates);
        var q2 = UsFormFigures.Form941(data, Year, 2, Rates);

        Assert.Equal(3800m, Line(q1, "2"));
        Assert.Equal(1900m, Line(q2, "2"));
        Assert.Equal(4000m, Line(q1, "5a wages"));
        Assert.Equal(496m, Line(q1, "5a"));
    }

    [Fact]
    public void Form941Line1CountsThePayPeriodThatHoldsThe12th()
    {
        var data = Company(Worker("EMP-001", "Casey Jones"), Worker("EMP-002", "Dana Smith"));
        Approve(data, new DateTime(Year, 3, 19));
        Approve(data, new DateTime(Year, 4, 9));

        Assert.Equal(2m, Line(UsFormFigures.Form941(data, Year, 1, Rates), "1"));
        Assert.Equal(0m, Line(UsFormFigures.Form941(data, Year, 2, Rates), "1"));
    }

    [Fact]
    public void EarlierThisYearCountsInItsQuarter()
    {
        var worker = Worker("EMP-001", "Casey Jones");
        worker.EarlierThisYear = new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 5, 31),
            GrossPay = 10_000m,
            UsTaxes =
            [
                new UsTaxAmount { Code = "federal", TaxableWages = 10_000m, Withheld = 1_000m },
                new UsTaxAmount { Code = "social-security", TaxableWages = 10_000m, Withheld = 620m },
                new UsTaxAmount { Code = "medicare", TaxableWages = 10_000m, Withheld = 145m },
            ],
        };
        var data = Company(worker);
        Approve(data, new DateTime(Year, 8, 6));

        Assert.Equal(0m, Line(UsFormFigures.Form941(data, Year, 1, Rates), "2"));
        Assert.Equal(10_000m, Line(UsFormFigures.Form941(data, Year, 2, Rates), "2"));
        Assert.Equal(1_000m, Line(UsFormFigures.Form941(data, Year, 2, Rates), "3"));
        Assert.Equal(2_000m, Line(UsFormFigures.Form941(data, Year, 3, Rates), "2"));
        Assert.Equal(12_000m, Assert.Single(UsFormFigures.W2s(data, Year, Rates)).Box1);
    }

    [Fact]
    public void ChangedSinceFiledAfterVoid()
    {
        var data = Company(Worker("EMP-001", "Casey Jones"));
        Approve(data, new DateTime(Year, 1, 15));
        var second = Approve(data, new DateTime(Year, 1, 29));
        Assert.Null(data.UsFiledForms);

        var filed = UsFormFigures.MarkFiled(data, UsFormKind.Form941, Year, 1, null, UsFormFigures.Form941(data, Year, 1, Rates));
        Assert.Empty(UsFormFigures.ChangedSinceFiled(data, filed, UsFormFigures.Form941(data, Year, 1, Rates), Rates));

        UsTestPayroll.Service(Rates).Void(data, second);
        var changes = UsFormFigures.ChangedSinceFiled(data, filed, UsFormFigures.Form941(data, Year, 1, Rates), Rates);

        Assert.Same(filed, Assert.Single(data.UsFiledForms!));
        var line2 = Assert.Single(changes, c => c.Filed.Line == "2");
        Assert.Equal(4000m, line2.Filed.Amount);
        Assert.Equal(2000m, line2.Now);
        Assert.DoesNotContain(changes, c => c.Filed.Line == "1");
    }

    [Fact]
    public void Form940CapsEachEmployeeAtTheFutaWageBase()
    {
        var worker = Worker("EMP-001", "Casey Jones");
        worker.EarlierThisYear = new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 2, 28),
            GrossPay = 6_000m,
            UsTaxes = [new UsTaxAmount { Code = "futa", TaxableWages = 6_000m, Withheld = 36m }],
        };
        var data = Company(worker);
        Approve(data, new DateTime(Year, 3, 12));

        var lines = UsFormFigures.Form940(data, Year, Rates);

        Assert.Equal(8_000m, Line(lines, "3"));
        Assert.Equal(0m, Line(lines, "4"));
        Assert.Equal(1_000m, Line(lines, "5"));
        Assert.Equal(7_000m, Line(lines, "7"));
        Assert.Equal(42m, Line(lines, "8"));
        Assert.Equal(42m, Line(lines, "12"));
    }

    [Fact]
    public void Form941Line13CountsEachDepositOnce()
    {
        var data = Company(Worker("EMP-001", "Casey Jones"));
        Approve(data, new DateTime(Year, 1, 15));
        Approve(data, new DateTime(Year, 1, 29));
        var irs = UsRemittances.Owed(data, new DateTime(Year, 2, 1)).Single(o => o.AgencyId == "irs");
        var expense = UsRemittances.Record(data, irs, new DateTime(Year, 2, 12));

        Assert.Equal(expense.Total, Line(UsFormFigures.Form941(data, Year, 1, Rates), "13"));
    }

    [Fact]
    public void Form941Line13CountsEachQuartersOwnDeposit()
    {
        var data = Company(Worker("EMP-001", "Casey Jones"));
        Approve(data, new DateTime(Year, 3, 26));
        Approve(data, new DateTime(Year, 4, 9));
        var deposits = UsRemittances.Owed(data, new DateTime(Year, 4, 10), Rates).Where(o => o.AgencyId == "irs").ToList();
        Assert.Equal(2, deposits.Count);
        var march = UsRemittances.Record(data, deposits[0], new DateTime(Year, 4, 15));
        var april = UsRemittances.Record(data, deposits[1], new DateTime(Year, 5, 14));

        var q1 = UsFormFigures.Form941(data, Year, 1, Rates);
        var q2 = UsFormFigures.Form941(data, Year, 2, Rates);

        Assert.Equal(march.Total, Line(q1, "13"));
        Assert.Equal(april.Total, Line(q2, "13"));
        Assert.Equal(Line(q1, "12"), Line(q1, "13"));
        Assert.Equal(Line(q2, "12"), Line(q2, "13"));
    }

    [Fact]
    public void Form941Line13KeepsTheDepositOfAVoidedRun()
    {
        var data = Company(Worker("EMP-001", "Casey Jones"));
        var run = Approve(data, new DateTime(Year, 1, 15));
        var irs = UsRemittances.Owed(data, new DateTime(Year, 1, 16)).Single(o => o.AgencyId == "irs");
        var expense = UsRemittances.Record(data, irs, new DateTime(Year, 2, 12));

        UsTestPayroll.Service(Rates).Void(data, run);
        var q1 = UsFormFigures.Form941(data, Year, 1, Rates);

        Assert.Equal(0m, Line(q1, "12"));
        Assert.Equal(expense.Total, Line(q1, "13"));
    }

    [Fact]
    public void Form940WorksOutEarlierFutaWagesWhenTheRowIsBlank()
    {
        var casey = Worker("EMP-001", "Casey Jones");
        casey.EarlierThisYear = new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 5, 31),
            GrossPay = 20_000m,
            UsTaxes = [new UsTaxAmount { Code = "futa" }, new UsTaxAmount { Code = "sui:OH" }],
        };
        var dana = Worker("EMP-002", "Dana Smith");
        dana.Us!.ExemptFromFuta = true;
        dana.EarlierThisYear = new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 5, 31),
            GrossPay = 5_000m,
            UsTaxes = [new UsTaxAmount { Code = "futa" }],
        };
        var data = Company(casey, dana);

        var lines = UsFormFigures.Form940(data, Year, Rates);

        Assert.Equal(25_000m, Line(lines, "3"));
        Assert.Equal(5_000m, Line(lines, "4"));
        Assert.Equal(13_000m, Line(lines, "5"));
        Assert.Equal(7_000m, Line(lines, "7"));

        // The fake Ohio's unemployment wage base is 10,000, so only that much of the 20,000 is taxable.
        var unemployment = UsFormFigures.StateQuarter(data, "OH", Year, 2, UsFormKind.StateUnemployment, Rates);
        Assert.Equal(20_000m, Line(unemployment, "unemployment gross"));
        Assert.Equal(10_000m, Line(unemployment, "unemployment wages"));
    }

    [Fact]
    public void ScheduleARoundsEachStatesCreditReductionOnceAcrossItsEmployees()
    {
        // Schedule A (Form 940) for 2026: 3 x 6,999.17 = 20,997.51 x 1.5% = 314.96, where three rounded 104.99s would make 314.97.
        const int year = 2026;
        Employee Californian(string id, string name)
        {
            var worker = Worker(id, name);
            worker.Province = "CA";
            worker.EarlierThisYear = new EarlierThisYear { Year = year, PaidThrough = new DateTime(year, 5, 31), GrossPay = 6_999.17m };
            return worker;
        }

        var data = Company(Californian("EMP-001", "Ana Diaz"), Californian("EMP-002", "Ben Ito"), Californian("EMP-003", "Cy Lam"));

        var lines = UsFormFigures.Form940(data, year, Rates);

        Assert.Equal(20_997.51m, Line(lines, "A CA wages"));
        Assert.Equal(314.96m, Line(lines, "A CA"));
        Assert.Equal(314.96m, Line(lines, "11"));
    }

    [Fact]
    public void Form944LinesSumTheYear()
    {
        var data = Company(Worker("EMP-001", "Casey Jones", FlatDeduction(UsDeductionKind.Traditional401k, 100m)));
        data.Settings.Company.UsPayroll!.FilesForm944 = true;
        Approve(data, new DateTime(Year, 2, 12));
        Approve(data, new DateTime(Year, 11, 5));
        // Until the year is over a Form 944 filer deposits on its schedule, so each pay run is its own deposit.
        var deposits = UsRemittances.Owed(data, new DateTime(Year, 11, 6)).Where(o => o.AgencyId == "irs").ToList();
        Assert.Equal(2, deposits.Count);
        var paid = deposits.Sum(irs => UsRemittances.Record(data, irs, new DateTime(Year, 12, 1)).Total);

        var lines = UsFormFigures.Form944(data, Year, Rates);
        var federal = Line(UsFormFigures.Form941(data, Year, 1, Rates), "3") + Line(UsFormFigures.Form941(data, Year, 4, Rates), "3");

        Assert.Equal(3_800m, Line(lines, "1"));
        Assert.Equal(federal, Line(lines, "2"));
        Assert.Equal(4_000m, Line(lines, "4a wages"));
        Assert.Equal(496m, Line(lines, "4a"));
        Assert.Equal(4_000m, Line(lines, "4c wages"));
        Assert.Equal(116m, Line(lines, "4c"));
        Assert.Equal(0m, Line(lines, "4d"));
        Assert.Equal(612m, Line(lines, "4e"));
        Assert.Equal(federal + 612m, Line(lines, "5"));
        Assert.Equal(Line(lines, "5"), Line(lines, "9"));
        Assert.Equal(paid, Line(lines, "10"));
        Assert.Equal(Line(lines, "9"), Line(lines, "10"));
    }

    [Fact]
    public void W2PdfRenders()
    {
        var casey = Worker("EMP-001", "Casey Jones", FlatDeduction(UsDeductionKind.Traditional401k, 100m),
            FlatDeduction(UsDeductionKind.Hsa, 50m));
        casey.Us!.RetirementPlan = true;
        casey.Us.EmployerHsaPerPeriod = 25m;
        var dana = Worker("EMP-002", "Dana Smith");
        dana.Us!.HomeLocalAreaIds = ["OH-18000"];
        var data = Company(casey, dana);
        var run = Approve(data, new DateTime(Year, 1, 15));
        run.Lines[0].Us!.OvertimePay = 300m;

        byte[] bytes = W2PdfRenderer.Render(data, UsFormFigures.W2s(data, Year, Rates));

        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));

        string? path = Environment.GetEnvironmentVariable("US_W2_SAMPLE_PATH");

        if (!string.IsNullOrEmpty(path))
        {
            File.WriteAllBytes(path, bytes);
        }
    }
}
