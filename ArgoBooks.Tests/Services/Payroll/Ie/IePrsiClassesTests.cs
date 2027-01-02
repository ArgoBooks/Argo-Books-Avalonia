using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>The PRSI class a new employee starts on, what an RPN changes, and Class M for the under 16s.</summary>
public class IePrsiClassesTests
{
    [Theory]
    [InlineData(IeDirector.Proprietary, IePrsiClass.S)]
    [InlineData(IeDirector.NonProprietary, IePrsiClass.A)]
    [InlineData(IeDirector.NotDirector, IePrsiClass.A)]
    public void AProprietaryDirectorDefaultsToClassS(IeDirector director, IePrsiClass expected)
    {
        Assert.Equal(expected, IePrsiClasses.DefaultFor(director));
    }

    [Fact]
    public void AnRpnWithoutAClassOrTheStatePensionFlagChangesNothing()
    {
        Assert.Equal(IePrsiClass.S, IePrsiClasses.AfterRpn(IePrsiClass.S, new IeRpn()));
        Assert.Equal(IePrsiClass.A, IePrsiClasses.AfterRpn(IePrsiClass.A, null));
        Assert.Equal(IePrsiClass.A, IePrsiClasses.AfterRpn(IePrsiClass.A, new IeRpn { PrsiClass = "" }));
    }

    [Fact]
    public void TheStatePensionContributoryFlagMovesTheEmployeeToClassJ()
    {
        Assert.Equal(IePrsiClass.J, IePrsiClasses.AfterRpn(IePrsiClass.A, new IeRpn { StatePensionContributory = true }));
        Assert.Equal(IePrsiClass.J, IePrsiClasses.For(IeDirector.NotDirector, new IeRpn { StatePensionContributory = true }));
    }

    [Theory]
    [InlineData("A1", IePrsiClass.A)]
    [InlineData("s1", IePrsiClass.S)]
    [InlineData(" J0 ", IePrsiClass.J)]
    [InlineData("M", IePrsiClass.M)]
    public void TheClassAnRpnCarriesReplacesTheCurrentOne(string carried, IePrsiClass expected)
    {
        Assert.Equal(expected, IePrsiClasses.AfterRpn(IePrsiClass.S, new IeRpn { PrsiClass = carried }));
    }

    [Fact]
    public void AClassTheRpnCarriesWinsOverTheStatePensionFlag()
    {
        Assert.Equal(IePrsiClass.A, IePrsiClasses.AfterRpn(IePrsiClass.J, new IeRpn { PrsiClass = "A1", StatePensionContributory = true }));
    }

    [Fact]
    public void AClassArgoBooksDoesntWorkOutLeavesTheCurrentOne()
    {
        Assert.Null(IePrsiClasses.FromRevenue("B1"));
        Assert.Equal(IePrsiClass.A, IePrsiClasses.AfterRpn(IePrsiClass.A, new IeRpn { PrsiClass = "K1" }));
    }

    [Fact]
    public void ForStartsFromTheDirectorDefault()
    {
        Assert.Equal(IePrsiClass.S, IePrsiClasses.For(IeDirector.Proprietary, null));
        Assert.Equal(IePrsiClass.A, IePrsiClasses.For(IeDirector.Proprietary, new IeRpn { PrsiClass = "A1" }));
    }

    [Fact]
    public void UnderClassMAgeIsJudgedOnThePayDate()
    {
        var payDate = new DateTime(2027, 1, 29, 18, 0, 0);

        Assert.True(IePrsiClasses.IsUnderClassMAge(new DateTime(2011, 1, 30), payDate, 16));
        Assert.False(IePrsiClasses.IsUnderClassMAge(new DateTime(2011, 1, 29), payDate, 16));
        Assert.False(IePrsiClasses.IsUnderClassMAge(null, payDate, 16));
    }
}
