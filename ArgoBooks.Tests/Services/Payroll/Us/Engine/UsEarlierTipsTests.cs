using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>Tips from before the company used the app: Social Security tips, all tips reported and the uncollected tax the earlier payroll wrote off.</summary>
public class UsEarlierTipsTests
{
    private const int Year = 2026;

    private static CompanyData Data(Employee employee)
    {
        var data = new CompanyData();
        data.Employees.Add(employee);
        return data;
    }

    private static Employee Tipped(EarlierThisYear earlier)
    {
        Employee employee = Employee("TX", us: new UsEmployee { Ssn = "123-45-6789", GetsTips = true });
        employee.EarlierThisYear = earlier;
        return employee;
    }

    /// <summary>10,000 of pay up to 31 May with 900 of tips reported, 800 of them Social Security tips, and 12.00 and 3.00 never collected on them.</summary>
    private static EarlierThisYear WholeYear() => new()
    {
        Year = Year,
        PaidThrough = new DateTime(Year, 5, 31),
        GrossPay = 10_000m,
        UsTipsReported = 900m,
        UsSocialSecurityTips = 800m,
        UsUncollectedSocialSecurity = 12m,
        UsUncollectedMedicare = 3m,
        UsTaxes =
        [
            new UsTaxAmount { Code = "federal", TaxableWages = 10_000m, Withheld = 1_000m },
            new UsTaxAmount { Code = "social-security", TaxableWages = 9_200m, Withheld = 608m },
            new UsTaxAmount { Code = "medicare", TaxableWages = 10_000m, Withheld = 142m },
        ],
    };

    [Fact]
    public void EarlierSocialSecurityTipsCountTowardTheBase()
    {
        // A typed Social Security wages cell is W-2 box 3, which leaves the box 7 tips out.
        Employee employee = Tipped(new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 6, 30),
            GrossPay = 184_000m,
            UsSocialSecurityTips = 4_000m,
            UsTaxes = [new UsTaxAmount { Code = "social-security", TaxableWages = 180_000m, Withheld = 11_408m }],
        });

        UsYearToDate ytd = UsYearToDate.For(Data(employee), employee, PayDate, null);

        Assert.Equal(184_000m, ytd.WagesFor("social-security"));
    }

    [Fact]
    public void ABlankEarlierSocialSecurityCellAlreadyHoldsTheTips()
    {
        Employee employee = Tipped(new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 6, 30),
            GrossPay = 10_000m,
            UsSocialSecurityTips = 800m,
            UsTaxes = [new UsTaxAmount { Code = "social-security", Withheld = 620m }],
        });

        UsYearToDate ytd = UsYearToDate.For(Data(employee), employee, PayDate, null);
        UsW2 w2 = Assert.Single(UsFormFigures.W2s(Data(employee), Year, UsTestPayroll.Rates()));

        Assert.Equal(10_000m, ytd.WagesFor("social-security"));
        Assert.Equal((9_200m, 800m), (w2.Box3, w2.Box7));
    }

    [Fact]
    public void AnEmployeeExemptFromSocialSecurityHasNoEarlierSocialSecurityTips()
    {
        Employee typed = Tipped(new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 5, 31),
            GrossPay = 10_000m,
            UsSocialSecurityTips = 800m,
            UsTaxes = [new UsTaxAmount { Code = "social-security", TaxableWages = 5_000m }],
        });
        typed.Us!.ExemptFromSocialSecurityAndMedicare = true;
        Employee blank = Tipped(WholeYear());
        blank.Us!.ExemptFromSocialSecurityAndMedicare = true;
        blank.EarlierThisYear!.UsTaxes = [new UsTaxAmount { Code = "social-security" }, new UsTaxAmount { Code = "medicare" }];
        CompanyData data = Data(blank);

        UsW2 w2 = Assert.Single(UsFormFigures.W2s(data, Year, UsTestPayroll.Rates()));
        var april = UsFormFigures.Form941(data, Year, 2, UsTestPayroll.Rates());

        Assert.Equal(5_000m, UsYearToDate.For(Data(typed), typed, PayDate, null).WagesFor("social-security"));
        Assert.Equal((0m, 0m), (w2.Box3, w2.Box7));
        Assert.DoesNotContain(w2.Box12, b => b.Code is "A" or "B");
        Assert.Equal(0m, april.Single(l => l.Line == "5a wages").Amount);
        Assert.DoesNotContain(april, l => l.Line is "5b wages" or "9");
    }

    [Fact]
    public void EarlierTipsReachTheW2()
    {
        UsW2 w2 = Assert.Single(UsFormFigures.W2s(Data(Tipped(WholeYear())), Year, UsTestPayroll.Rates()));

        Assert.Equal(900m, w2.Box12.Single(b => b.Code == "TP").Amount);
        Assert.Equal(800m, w2.Box7);
        Assert.Equal(9_200m, w2.Box3);
        Assert.Equal(10_000m, w2.Box5);
        Assert.Equal(12.00m, w2.Box12.Single(b => b.Code == "A").Amount);
        Assert.Equal(3.00m, w2.Box12.Single(b => b.Code == "B").Amount);
    }

    [Fact]
    public void EarlierQuarterTipsReachThe941()
    {
        // The year has 1,500 of Social Security tips and 20.00 + 5.00 uncollected, of which April to 31 May has 800 and 12.00 + 3.00.
        EarlierThisYear earlier = WholeYear();
        earlier.UsTipsReported = 1_600m;
        earlier.UsSocialSecurityTips = 1_500m;
        earlier.UsUncollectedSocialSecurity = 20m;
        earlier.UsUncollectedMedicare = 5m;
        earlier.UsTaxes =
        [
            new UsTaxAmount { Code = "federal", TaxableWages = 10_000m, Withheld = 1_000m },
            new UsTaxAmount { Code = "social-security", TaxableWages = 8_500m, Withheld = 600m },
            new UsTaxAmount { Code = "medicare", TaxableWages = 10_000m, Withheld = 140m },
        ];
        earlier.UsQuarter = new UsEarlierQuarter
        {
            GrossPay = 2_000m,
            UsTipsReported = 900m,
            UsSocialSecurityTips = 800m,
            UsUncollectedSocialSecurity = 12m,
            UsUncollectedMedicare = 3m,
            UsTaxes =
            [
                new UsTaxAmount { Code = "federal", TaxableWages = 2_000m, Withheld = 200m },
                new UsTaxAmount { Code = "social-security", TaxableWages = 1_200m, Withheld = 112m },
                new UsTaxAmount { Code = "medicare", TaxableWages = 2_000m, Withheld = 26m },
            ],
        };
        CompanyData data = Data(Tipped(earlier));

        var april = UsFormFigures.Form941(data, Year, 2, UsTestPayroll.Rates());
        var january = UsFormFigures.Form941(data, Year, 1, UsTestPayroll.Rates());
        UsW2 w2 = Assert.Single(UsFormFigures.W2s(data, Year, UsTestPayroll.Rates()));

        Assert.Equal(1_200m, april.Single(l => l.Line == "5a wages").Amount);
        Assert.Equal(800.00m, april.Single(l => l.Line == "5b wages").Amount);
        Assert.Equal(-15.00m, april.Single(l => l.Line == "9").Amount);
        Assert.Equal(700m, january.Single(l => l.Line == "5b wages").Amount);
        Assert.Equal(-10.00m, january.Single(l => l.Line == "9").Amount);
        Assert.Equal((1_500m, 20m, 5m, 1_600m),
            (w2.Box7, w2.Box12.Single(b => b.Code == "A").Amount, w2.Box12.Single(b => b.Code == "B").Amount, w2.Box12.Single(b => b.Code == "TP").Amount));
    }

    [Fact]
    public void EarlierUncollectedIsNotCollectedAgain()
    {
        // The earlier payroll already wrote the 12.00 and 3.00 off, so the next pay neither collects them nor gives them up a second time.
        Employee employee = Tipped(WholeYear());
        CompanyData data = Data(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine(new FakeStates()).Calculate(
            Input(employee, Edition(State("TX", hasIncomeTax: false)), 1_000m, yearToDate: ytd));

        Assert.Empty(ytd.OpenTipShortfalls);
        Assert.All(result.Taxes, t => Assert.Equal(0m, t.CollectedForEarlier + t.WrittenOff));
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-001",
            PayDate = PayDate,
            Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeId = employee.Id,
                    BasePay = 1_000m,
                    GrossPay = result.GrossPay,
                    NetPay = result.NetPay,
                    Us = new UsPayLine { Taxes = [.. result.Taxes], Deductions = [.. result.Deductions] },
                },
            ],
        });
        UsW2 w2 = Assert.Single(UsFormFigures.W2s(data, Year, UsTestPayroll.Rates()));

        Assert.DoesNotContain(UsFormFigures.Form941(data, Year, 3, UsTestPayroll.Rates()), l => l.Line == "9");
        Assert.Equal((12.00m, 3.00m), (w2.Box12.Single(b => b.Code == "A").Amount, w2.Box12.Single(b => b.Code == "B").Amount));
    }
}
