using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The Skills Development Levy: 0.25% of each employee's wages up to S$4,500, S$2 to S$11.25, to the cent, and the month's total rounded down to the dollar.</summary>
public class SgSdlTests
{
    private static readonly SgSdlRates Rates = SgFundTestRates.Sdl();

    private static decimal D(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("609.50", "2.00")]
    [InlineData("2000", "5.00")]
    [InlineData("4500", "11.25")]
    [InlineData("4502.03", "11.25")]
    [InlineData("10000", "11.25")]
    [InlineData("150.80", "2.00")]
    [InlineData("2003", "5.01")]
    [InlineData("3350", "8.38")]
    [InlineData("2345.67", "5.86")]
    [InlineData("0", "0")]
    public void EachEmployeesLevyIsRoundedHalfUpToTheCentBetweenTheMinimumAndMaximum(string wages, string levy)
    {
        Assert.Equal(D(levy), SgSdl.ForEmployee(Rates, D(wages)));
    }

    [Fact]
    public void CpfBoardsExampleAddsTo40Point75AndPays40()
    {
        decimal total = new[] { 609.50m, 2_000m, 4_500m, 4_502.03m, 10_000m }.Sum(w => SgSdl.ForEmployee(Rates, w));

        Assert.Equal(40.75m, total);
        Assert.Equal(40m, SgSdl.Payable(total));
    }

    [Theory]
    [InlineData("63.55", "63")]
    [InlineData("54.38", "54")]
    [InlineData("63.00", "63")]
    [InlineData("2.99", "2")]
    [InlineData("0", "0")]
    public void TheMonthsTotalIsRoundedDownToTheDollar(string total, string payable)
    {
        Assert.Equal(D(payable), SgSdl.Payable(D(total)));
    }

    [Fact]
    public void ABonusIsAddedToTheMonthsWagesBeforeTheLevy()
    {
        Assert.Equal(10m, SgSdl.ForEmployee(Rates, 3_000m + 1_000m));
    }

    [Theory]
    [InlineData("Farah Rahman", "11.25", "11.25")]
    [InlineData("Tan Wei Ming", "11.25", "11.25")]
    [InlineData("Nurul Huda binte Ismail", "8.38", "11.25")]
    [InlineData("Arjun s/o Ramasamy", "6.00", "11.25")]
    [InlineData("Chen Mei Ling", "10.00", "10.00")]
    [InlineData("Daniel Pereira", "3.00", "3.00")]
    [InlineData("Rizal bin Hamzah", "4.50", "5.55")]
    public void SampleStaffLevyInOctoberAndDecember(string employee, string october, string december)
    {
        var staff = SgFundTestRates.Staff[employee];

        Assert.Equal(D(october), SgSdl.ForEmployee(Rates, staff.October));
        Assert.Equal(D(december), SgSdl.ForEmployee(Rates, staff.December));
    }

    [Fact]
    public void SampleOctoberTotals54Point38AndPays54()
    {
        decimal total = SgFundTestRates.Staff.Values.Sum(s => SgSdl.ForEmployee(Rates, s.October));

        Assert.Equal(54.38m, total);
        Assert.Equal(54m, SgSdl.Payable(total));
    }

    [Fact]
    public void SampleDecemberTotals63Point55AndPays63WithARoundingOfMinus55Cents()
    {
        decimal total = SgFundTestRates.Staff.Values.Sum(s => SgSdl.ForEmployee(Rates, s.December));

        Assert.Equal(63.55m, total);
        Assert.Equal(63m, SgSdl.Payable(total));
        Assert.Equal(-0.55m, SgSdl.Payable(total) - total);
    }

    [Fact]
    public void RizalsFinalPayInFebruary2027Is4Point83()
    {
        Assert.Equal(4.83m, SgSdl.ForEmployee(Rates, 1_932.69m));
    }
}
