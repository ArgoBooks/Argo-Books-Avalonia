using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from Booklet A (Rev. 2025) Appendix Part 1: annual wages, less 1,144 per allowance and 4,350, taxed on the annual table, divided by the periods.
public class HiWithholdingTests
{
    private static readonly HiWithholding Hi = new();

    private static UsStateRates Rates() => UsTestEditions.Load("2026-07").StateFor("HI", new DateTime(2026, 7, 15))!;

    private static UsStateForm Form(string status, int allowances = 0) => new()
    {
        Fields = new Dictionary<string, string> { [UsStateForm.FilingStatusKey] = status, [UsStateForm.AllowancesKey] = allowances.ToString() },
    };

    private static decimal Tax(UsStateForm form, decimal wages, int periods, decimal supplemental = 0m) =>
        Hi.Withhold(new UsStateWithholdingInput(Rates(), wages, supplemental, periods, new DateTime(2026, 7, 15), form,
            new UsW4(), 0m, 0m, 0m, 0m, true, "HI"));

    [Fact]
    public void ImplementedAndCertificateHasStatusAndAllowances()
    {
        Assert.True(Hi.IsImplemented);
        Assert.Equal([UsStateForm.FilingStatusKey, UsStateForm.AllowancesKey], Hi.FormFields.Select(f => f.Key).ToArray());
        Assert.Equal(["single", "married", "marriedHigherSingle", "disabled", "militarySpouse"],
            Hi.FormFields[0].Options!.Select(o => o.Key).ToArray());
    }

    [Fact]
    public void GuideExample_SingleWeekly500With3Allowances()
    {
        // Booklet A Part 1 example: 26,000 - 3,432 - 4,350 = 18,218; 288.00 + 3,818 x 5.5% = 497.99; / 52 = 9.58.
        Assert.Equal(9.58m, Tax(Form("single", 3), 500m, 52));
    }

    [Fact]
    public void Single_Biweekly2000_NoAllowances_36000Band()
    {
        // 52,000 - 4,350 = 47,650; 1,675 + 7.2% x 11,650 = 2,513.80; / 26 = 96.68.
        Assert.Equal(96.68m, Tax(Form("single"), 2000m, 26));
    }

    [Fact]
    public void Married_Semimonthly3000_2Allowances_48000Band()
    {
        // 72,000 - 2,288 - 4,350 = 65,362; 1,718 + 6.8% x 17,362 = 2,898.62; / 24 = 120.78.
        Assert.Equal(120.78m, Tax(Form("married", 2), 3000m, 24));
    }

    [Fact]
    public void MarriedWithholdingAtHigherSingleRate_Monthly4000_UsesSingleTable()
    {
        // 48,000 - 1,144 - 4,350 = 42,506; single 1,675 + 7.2% x 6,506 = 2,143.43; / 12 = 178.62.
        Assert.Equal(178.62m, Tax(Form("marriedHigherSingle", 1), 4000m, 12));
    }

    [Fact]
    public void WageBelowTheExtraAllowance_WithholdsNothing()
    {
        // 80 x 52 = 4,160, less 4,350 is negative, so fully exempt.
        Assert.Equal(0m, Tax(Form("single"), 80m, 52));
    }

    [Fact]
    public void TaxUnderTenCents_IsNotWithheld()
    {
        // 90 x 52 - 4,350 = 330; 1.4% = 4.62; / 52 = 0.0888, under ten cents.
        Assert.Equal(0m, Tax(Form("single"), 90m, 52));
    }

    [Fact]
    public void FirstBracketOnly_Weekly100()
    {
        // 5,200 - 4,350 = 850; 1.4% = 11.90; / 52 = 0.2288 = 0.23.
        Assert.Equal(0.23m, Tax(Form("single"), 100m, 52));
    }

    [Fact]
    public void TopSingleBracket_Biweekly10000()
    {
        // 260,000 - 4,350 = 255,650; 8,391 + 7.9% x 130,650 = 18,712.35; / 26 = 719.71.
        Assert.Equal(719.71m, Tax(Form("single"), 10000m, 26));
    }

    [Fact]
    public void TopMarriedBracket_Monthly30000_1Allowance()
    {
        // 360,000 - 1,144 - 4,350 = 354,506; 16,782 + 7.9% x 104,506 = 25,037.97; / 12 = 2,086.50.
        Assert.Equal(2086.50m, Tax(Form("married", 1), 30000m, 12));
    }

    [Fact]
    public void MoreThanTenAllowances_UsesTheFormula()
    {
        // 31,200 - 12 x 1,144 - 4,350 = 13,122; 134 + 3.2% x 3,522 = 246.70; / 52 = 4.74.
        Assert.Equal(4.74m, Tax(Form("single", 12), 600m, 52));
    }

    [Fact]
    public void BonusPaidWithRegularWages_IsTaxedAsOnePayment()
    {
        // Section 14(e): 2,000 + 1,000 = 3,000 biweekly; 78,000 - 4,350 = 73,650; 2,539 + 7.6% x 25,650 = 4,488.40; / 26 = 172.63.
        Assert.Equal(172.63m, Tax(Form("single"), 2000m, 26, supplemental: 1000m));
    }

    [Fact]
    public void CertifiedDisabledAndMilitarySpouse_AreNotWithheld()
    {
        Assert.Equal(0m, Tax(Form("disabled"), 2000m, 26));
        Assert.Equal(0m, Tax(Form("militarySpouse"), 2000m, 26));
    }

    [Fact]
    public void NoCertificate_IsSingleWithNoAllowances()
    {
        // The HW-4 instructions: without a certificate, withhold as single claiming no allowances.
        Assert.Equal(96.68m, Tax(new UsStateForm(), 2000m, 26));
    }

    [Fact]
    public void Table_MarriedBiweekly6510_AgreesWithTheBookletTableWithinRounding()
    {
        // 169,260 - 4,350 = 164,910; 5,078 + 7.6% x 68,910 = 10,315.16; / 26 = 396.74 (Part 3 table, 6,500 to 6,520, 0 allowances: 397).
        Assert.Equal(396.74m, Tax(Form("married"), 6510m, 26));
    }

    [Fact]
    public void Edition2027_HoldsTheDisabilityCapFromTheDlirNotice()
    {
        // No 2027 Booklet A or DLIR wage base is out yet, so the rest of the file is carried forward.
        UsStateRates hi = UsTestEditions.Load("2027-01").StateFor("HI", new DateTime(2027, 1, 15))!;
        Assert.True(hi.CarriedForward);
        Assert.Equal(1564.18m, Assert.Single(hi.Programs).WeeklyWageCap);
        Assert.Equal(64500m, hi.Unemployment.WageBase);
    }

    [Fact]
    public void Engine_Biweekly2000_ShowsStateUnemploymentAcrossTheBaseAndTdi()
    {
        // Income tax 96.68 (hand worked above). Unemployment: 64,500 - 63,000 = 1,500 taxable x 2.41% = 36.15 employer.
        // TDI: 2,000 under the 1,500.21 x 52 / 26 = 3,000.42 cap x 0.5% = 10.00 employee.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = Employee("HI", us: new UsEmployee { StateForm = Form("single") });
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:HI", TaxableWages = 63000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, rates, 2000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:HI");
        Assert.Equal(96.68m, state.Employee);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:HI");
        Assert.Equal(1500m, sui.TaxableWages);
        Assert.Equal(36.15m, sui.Employer);
        UsTaxLine tdi = Assert.Single(result.Taxes, t => t.Code == "program:HI:TDI");
        Assert.Equal(10.00m, tdi.Employee);
        Assert.Equal(0m, tdi.Employer);
        Assert.Equal(2000m, tdi.TaxableWages);
    }
}
