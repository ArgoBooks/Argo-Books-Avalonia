using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll;

/// <summary>South Africa, Singapore and Ireland are recognised by name or code, and get their own payroll only once their release switch is on.</summary>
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
        Assert.False(CraFormat.IsIreland(country));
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
        Assert.False(CraFormat.IsIreland(country));
    }

    [Theory]
    [InlineData("Ireland")]
    [InlineData("IE")]
    [InlineData("IRL")]
    [InlineData("Republic of Ireland")]
    public void IrelandIsKnownByNameOrCode(string country)
    {
        Assert.True(CraFormat.IsIreland(country));
        Assert.False(CraFormat.IsSingapore(country));
        Assert.False(CraFormat.IsSouthAfrica(country));
    }

    [Theory]
    [InlineData("Northern Ireland")]
    [InlineData("United Kingdom")]
    [InlineData("Iceland")]
    [InlineData(null)]
    public void NorthernIrelandAndLookalikesAreNotIreland(string? country)
    {
        Assert.False(CraFormat.IsIreland(country));
    }

    [Theory]
    [InlineData("Samoa")]
    [InlineData("Sierra Leone")]
    [InlineData(null)]
    public void LookalikeCountriesAreNeither(string? country)
    {
        Assert.False(CraFormat.IsSouthAfrica(country));
        Assert.False(CraFormat.IsSingapore(country));
        Assert.False(CraFormat.IsIreland(country));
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
    [InlineData("Ireland", true, true, PayrollRegion.Canada)]
    public void ANewCountryGetsItsOwnPayrollOnlyOnceItIsReleased(string country, bool southAfrica, bool singapore, PayrollRegion expected) =>
        Assert.Equal(expected, PayrollRegions.Resolve(country, southAfrica, singapore));

    [Theory]
    [InlineData("Ireland", false, PayrollRegion.Canada)]
    [InlineData("Ireland", true, PayrollRegion.Ireland)]
    [InlineData("Northern Ireland", true, PayrollRegion.Canada)]
    [InlineData("Singapore", true, PayrollRegion.Canada)]
    public void IrelandGetsItsOwnPayrollOnlyOnceItIsReleased(string country, bool ireland, PayrollRegion expected) =>
        Assert.Equal(expected, PayrollRegions.Resolve(country, southAfrica: false, singapore: false, ireland));

    [Fact]
    public void IrishPayrollIsReleased()
    {
        Assert.True(IePayrollRelease.Ready);
        Assert.Equal(PayrollRegion.Ireland, PayrollRegions.For("Ireland"));
        Assert.True(PayrollAccess.CoversCountry("Ireland"));
    }

    [Fact]
    public void WhileTheSwitchesAreOffEachCountryGetsCanadianPayroll()
    {
        using var release = new PayrollReleaseScope(southAfrica: false, singapore: false, ireland: false);

        Assert.Equal(PayrollRegion.Canada, PayrollRegions.For("Singapore"));
        Assert.Equal(PayrollRegion.Canada, PayrollRegions.For("South Africa"));
        Assert.Equal(PayrollRegion.Canada, PayrollRegions.For("Ireland"));
    }

    [Fact]
    public void TheRegionFollowsTheSwitches()
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: true);

        Assert.Equal(PayrollRegion.Singapore, PayrollRegions.For("Singapore"));
        Assert.Equal(PayrollRegion.SouthAfrica, PayrollRegions.For("South Africa"));
        Assert.Equal(PayrollRegion.Ireland, PayrollRegions.For("Ireland"));
    }
}
