using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.India.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>PF on one member's month, against the worked amounts in the EPFO's FAQ on the ₹25,000 wage ceiling.</summary>
public class IndiaProvidentFundTests
{
    private static readonly IndiaProvidentFundRates Rates = IndiaRateTestData.ProvidentFund();
    private static readonly DateTime OctoberStart = new(2026, 10, 1);
    private static readonly DateTime OctoberEnd = new(2026, 10, 31);

    private static IndiaPfMonth October(decimal wages, bool pension = true, IndiaPfWageBasis basis = IndiaPfWageBasis.CodeWagesUpToCeiling,
        decimal basicPay = 0m, decimal voluntary = 0m) =>
        IndiaProvidentFund.For(new IndiaEmployee { PfMember = true, InPensionScheme = pension, PfWageBasis = basis, VoluntaryPfPercent = voluntary },
            wages, basicPay, OctoberStart, OctoberEnd, Rates);

    [Theory]
    [InlineData(10_000, 1_200, 833, 367, 50, 50)]
    [InlineData(15_000, 1_800, 1_250, 550, 75, 75)]
    [InlineData(20_000, 2_400, 1_666, 734, 100, 100)]
    [InlineData(25_000, 3_000, 2_083, 917, 125, 125)]
    public void TheFaqsWorkedAmountsForAPensionMember(int wages, int employee, int pension, int employerPf, int edli, int admin)
    {
        IndiaPfMonth pf = October(wages);

        Assert.Equal(employee, pf.Employee);
        Assert.Equal(pension, pf.Pension);
        Assert.Equal(employerPf, pf.EmployerPf);
        Assert.Equal(edli, pf.Edli);
        Assert.Equal(admin, pf.Admin);
    }

    [Fact]
    public void WagesAboveTheCeilingWithoutPensionPutTheWholeEmployerShareInPf()
    {
        IndiaPfMonth pf = October(35_000m, pension: false);

        Assert.Equal(25_000m, pf.PfWages);
        Assert.Equal(0m, pf.PensionWages);
        Assert.Equal(25_000m, pf.EdliWages);
        Assert.Equal(3_000m, pf.Employee);
        Assert.Equal(0m, pf.Pension);
        Assert.Equal(3_000m, pf.EmployerPf);
        Assert.Equal(125m, pf.Edli);
        Assert.Equal(125m, pf.Admin);
    }

    [Fact]
    public void PfOnAllCodeWagesKeepsPensionAndEdliAtTheCeiling()
    {
        IndiaPfMonth pf = October(40_000m, basis: IndiaPfWageBasis.AllCodeWages);

        Assert.Equal(40_000m, pf.PfWages);
        Assert.Equal(4_800m, pf.Employee);
        Assert.Equal(2_083m, pf.Pension);
        Assert.Equal(2_717m, pf.EmployerPf);
        Assert.Equal(125m, pf.Edli);
        Assert.Equal(200m, pf.Admin);
    }

    [Fact]
    public void PfOnBasicOnlyLeavesOtherWagesOut()
    {
        IndiaPfMonth pf = October(20_000m, basis: IndiaPfWageBasis.BasicUpToCeiling, basicPay: 12_000m);

        Assert.Equal(12_000m, pf.PfWages);
        Assert.Equal(1_440m, pf.Employee);
        Assert.Equal(1_000m, pf.Pension);
    }

    [Fact]
    public void VoluntaryPfIsTheEmployeesAloneAndUnmatched()
    {
        IndiaPfMonth pf = October(20_000m, voluntary: 5m);

        Assert.Equal(1_000m, pf.Voluntary);
        Assert.Equal(2_400m, pf.Employee);
        Assert.Equal(734m, pf.EmployerPf);
    }

    [Fact]
    public void SeptemberSplitsAtTheNewCeilingOnTheSeventeenth()
    {
        // The FAQ's scenario C: wages of ₹20,000 give PF wages of ₹17,333.33, 16 days at ₹15,000 and 14 at the full ₹20,000.
        IndiaPfMonth pf = IndiaProvidentFund.For(new IndiaEmployee { PfMember = true, InPensionScheme = true }, 20_000m, 0m,
            new DateTime(2026, 9, 1), new DateTime(2026, 9, 30), Rates);

        Assert.Equal(17_333m, pf.PfWages);
        Assert.Equal(2_080m, pf.Employee);
        Assert.Equal(1_444m, pf.Pension);
        Assert.Equal(636m, pf.EmployerPf);
        Assert.Equal(87m, pf.Edli);
        Assert.Equal(87m, pf.Admin);
    }

    [Fact]
    public void BeforeTheSeventeenthOfSeptemberTheCeilingIsFifteenThousand()
    {
        IndiaPfMonth pf = IndiaProvidentFund.For(new IndiaEmployee { PfMember = true, InPensionScheme = true }, 20_000m, 0m,
            new DateTime(2026, 8, 1), new DateTime(2026, 8, 31), Rates);

        Assert.Equal(1_800m, pf.Employee);
        Assert.Equal(1_250m, pf.Pension);
    }

    [Fact]
    public void PensionStopsOnTheMembersFiftyEighthBirthday()
    {
        IndiaPfMonth turning = IndiaProvidentFund.For(new IndiaEmployee { PfMember = true, InPensionScheme = true, DateOfBirth = new DateTime(1968, 10, 15) },
            20_000m, 0m, OctoberStart, OctoberEnd, Rates);
        IndiaPfMonth after = IndiaProvidentFund.For(new IndiaEmployee { PfMember = true, InPensionScheme = true, DateOfBirth = new DateTime(1968, 5, 1) },
            20_000m, 0m, OctoberStart, OctoberEnd, Rates);

        Assert.Equal(9_032m, turning.PensionWages);
        Assert.Equal(752m, turning.Pension);
        Assert.Equal(1_648m, turning.EmployerPf);
        Assert.Equal(0m, after.Pension);
        Assert.Equal(2_400m, after.EmployerPf);
        Assert.Equal(20_000m, after.EdliWages);
    }

    [Theory]
    [InlineData(25_000, "2026-12-01", true)]
    [InlineData(25_001, "2026-12-01", false)]
    [InlineData(20_000, "2026-06-01", false)]
    [InlineData(15_000, "2019-06-01", true)]
    public void OnlyThoseWithinTheCeilingWhenTheyJoinGoIntoThePensionScheme(int wages, string joined, bool joins)
    {
        Assert.Equal(joins, IndiaProvidentFund.JoinsPensionScheme(wages, DateTime.Parse(joined, System.Globalization.CultureInfo.InvariantCulture), Rates));
    }
}
