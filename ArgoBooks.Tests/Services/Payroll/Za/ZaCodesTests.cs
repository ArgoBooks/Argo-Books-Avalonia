using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The IRP5 source codes, statutory line codes, industry codes and country codes South African payroll writes.</summary>
public class ZaCodesTests
{
    [Theory]
    [InlineData("4102")]
    [InlineData("4115")]
    [InlineData("4116")]
    [InlineData("4118")]
    [InlineData("4120")]
    [InlineData("4141")]
    [InlineData("4142")]
    [InlineData("4149")]
    [InlineData("7002")]
    [InlineData("7004")]
    public void TaxAndLevyCodesKeepTheirCents(string code)
    {
        Assert.True(ZaIrp5Codes.IsCentsCode(code));
    }

    [Theory]
    [InlineData("3601")]
    [InlineData("3699")]
    [InlineData("4001")]
    [InlineData("4497")]
    public void IncomeAndDeductionCodesAreWholeRand(string code)
    {
        Assert.False(ZaIrp5Codes.IsCentsCode(code));
    }

    [Fact]
    public void NonTaxableCodesAreTheOnesGrossNonTaxableIncomeAdds()
    {
        Assert.True(ZaIrp5Codes.IsNonTaxable(ZaIrp5Codes.NonTaxableIncome));
        Assert.True(ZaIrp5Codes.IsNonTaxable(ZaIrp5Codes.ReimbursiveTravelNotTaxable));
        Assert.True(ZaIrp5Codes.IsNonTaxable(ZaIrp5Codes.NonTaxableAllowance));
        Assert.False(ZaIrp5Codes.IsNonTaxable(ZaIrp5Codes.Salary));
        Assert.False(ZaIrp5Codes.IsNonTaxable(ZaIrp5Codes.ReimbursiveTravel));
        Assert.False(ZaIrp5Codes.IsNonTaxable(ZaIrp5Codes.ReimbursiveTravelTaxed));
    }

    [Fact]
    public void PrintedCodesHaveEnglishTitles()
    {
        Assert.Equal("Salary and wages", ZaIrp5Codes.Title("3601"));
        Assert.Equal("Employer pension fund contributions", ZaIrp5Codes.Title("3817"));
        Assert.Equal("Employer pension fund contributions", ZaIrp5Codes.Title("4472"));
        Assert.Equal("Total tax, UIF and SDL", ZaIrp5Codes.Title("4149"));
        Assert.Equal("Reason for no tax", ZaIrp5Codes.Title("4150"));
        Assert.Null(ZaIrp5Codes.Title(ZaIrp5Codes.EtiTotal));
    }

    [Fact]
    public void FundsArePaidUnderTheirOwnAgency()
    {
        Assert.Equal("fund:pension", ZaStatutoryCodes.FundAgency("pension"));
    }

    [Fact]
    public void EachFundKindHasItsLineCodeAndName()
    {
        Assert.Equal(ZaStatutoryCodes.Annuity, ZaStatutoryCodes.CodeFor(ZaFundKind.RetirementAnnuity));
        Assert.Equal("Union or council", ZaStatutoryCodes.NameFor(ZaFundKind.UnionOrCouncil));
        Assert.All(Enum.GetValues<ZaFundKind>(), kind => Assert.NotEmpty(ZaStatutoryCodes.CodeFor(kind)));
    }

    [Fact]
    public void TheBakeryIndustryCodeIsKnown()
    {
        Assert.True(ZaSicCodes.IsKnown("10710"));
        Assert.Contains(ZaSicCodes.All, c => c.Code == "10710");
        Assert.False(ZaSicCodes.IsKnown("10711"));
    }

    [Fact]
    public void GovernmentIndustryCodesCannotClaimEti()
    {
        Assert.Contains("84111", ZaSicCodes.NoEti);
        Assert.DoesNotContain("10710", ZaSicCodes.NoEti);
        Assert.All(ZaSicCodes.NoEti, code => Assert.True(ZaSicCodes.IsKnown(code)));
    }

    [Fact]
    public void PassportCountriesMapToTheirAddressCodes()
    {
        Assert.Equal("ZA", ZaCountryCodes.Alpha2For("ZAF"));
        Assert.Equal("GB", ZaCountryCodes.Alpha2For("GBR"));
        Assert.Equal("ZN", ZaCountryCodes.Alpha2For("ZNC"));
        Assert.Null(ZaCountryCodes.Alpha2For("XXX"));
        Assert.All(ZaCountryCodes.All, c => Assert.True(c.Alpha2.Length == 2 && c.Alpha3.Length == 3));
    }
}
