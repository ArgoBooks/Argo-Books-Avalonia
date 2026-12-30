using ArgoBooks.Core.Services.Payroll;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll;

/// <summary>South Africa and Singapore are recognised by name or code, and get their own payroll only once their release switch is on.</summary>
[Collection(PayrollReleaseSwitchesCollection.Name)]
public class PayrollRegionTests
{
    [Theory]
    [InlineData("South Africa")]
    [InlineData("ZA")]
    [InlineData("ZAF")]
    [InlineData("Republic of South Africa")]
    public void SouthAfricaIsKnownByNameOrCode(string country)
    {
        Assert.True(CraFormat.IsSouthAfrica(country));
        Assert.False(CraFormat.IsSingapore(country));
    }

    [Theory]
    [InlineData("Singapore")]
    [InlineData("SG")]
    [InlineData("SGP")]
    [InlineData("Republic of Singapore")]
    public void SingaporeIsKnownByNameOrCode(string country)
    {
        Assert.True(CraFormat.IsSingapore(country));
        Assert.False(CraFormat.IsSouthAfrica(country));
    }

    [Theory]
    [InlineData("Samoa")]
    [InlineData("Sierra Leone")]
    [InlineData(null)]
    public void LookalikeCountriesAreNeither(string? country)
    {
        Assert.False(CraFormat.IsSouthAfrica(country));
        Assert.False(CraFormat.IsSingapore(country));
    }

    [Theory]
    [InlineData("Singapore", false, false, PayrollRegion.Canada)]
    [InlineData("Singapore", false, true, PayrollRegion.Singapore)]
    [InlineData("Singapore", true, false, PayrollRegion.Canada)]
    [InlineData("South Africa", true, false, PayrollRegion.SouthAfrica)]
    [InlineData("South Africa", false, true, PayrollRegion.Canada)]
    [InlineData("India", true, true, PayrollRegion.India)]
    [InlineData("United States", true, true, PayrollRegion.UnitedStates)]
    [InlineData("Germany", true, true, PayrollRegion.Canada)]
    public void ANewCountryGetsItsOwnPayrollOnlyOnceItIsReleased(string country, bool southAfrica, bool singapore, PayrollRegion expected) =>
        Assert.Equal(expected, PayrollRegions.Resolve(country, southAfrica, singapore));

    [Fact]
    public void WhileTheSwitchesAreOffBothCountriesGetCanadianPayroll()
    {
        using var release = new PayrollReleaseScope(southAfrica: false, singapore: false);

        Assert.Equal(PayrollRegion.Canada, PayrollRegions.For("Singapore"));
        Assert.Equal(PayrollRegion.Canada, PayrollRegions.For("South Africa"));
    }

    [Fact]
    public void TheRegionFollowsTheSwitches()
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true);

        Assert.Equal(PayrollRegion.Singapore, PayrollRegions.For("Singapore"));
        Assert.Equal(PayrollRegion.SouthAfrica, PayrollRegions.For("South Africa"));
    }
}
