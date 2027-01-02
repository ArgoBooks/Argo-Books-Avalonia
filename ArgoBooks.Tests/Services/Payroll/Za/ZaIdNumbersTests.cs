using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The check digits on South African identity, tax and employer reference numbers.</summary>
public class ZaIdNumbersTests
{
    [Theory]
    [InlineData("8001015009087")]
    [InlineData("8206140231080")]
    [InlineData("6003145107080")]
    [InlineData("9509020449089")]
    [InlineData("0204205822081")]
    [InlineData("9911055390081")]
    [InlineData("0501220688086")]
    public void IdNumbersWithTheRightCheckDigitAreValid(string id)
    {
        Assert.True(ZaIdNumbers.IsValidIdNumber(id));
    }

    [Theory]
    [InlineData("8001015009088")]
    [InlineData("800101500908")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("ABCDEFGHIJKLM")]
    [InlineData("80010150090870")]
    public void IdNumbersThatFailTheCheckAreInvalid(string? id)
    {
        Assert.False(ZaIdNumbers.IsValidIdNumber(id));
    }

    [Fact]
    public void ABirthDateNotAfterTodayIsInThisCentury()
    {
        Assert.Equal(new DateTime(2002, 4, 20), ZaIdNumbers.BirthDate("0204205822081", new DateTime(2027, 1, 4)));
    }

    [Fact]
    public void ABirthDateThatWouldBeInTheFutureIsInTheLastCentury()
    {
        Assert.Equal(new DateTime(1960, 3, 14), ZaIdNumbers.BirthDate("6003145107080", new DateTime(2027, 1, 4)));
    }

    [Fact]
    public void AnInvalidIdNumberHasNoBirthDate()
    {
        Assert.Null(ZaIdNumbers.BirthDate("8001015009088", new DateTime(2027, 1, 4)));
        Assert.Null(ZaIdNumbers.BirthDate(null, new DateTime(2027, 1, 4)));
    }

    [Theory]
    [InlineData("0001339050")]
    [InlineData("0667056642")]
    [InlineData("0123456782")]
    [InlineData("0305678120")]
    [InlineData("1044567897")]
    [InlineData("2013987652")]
    [InlineData("3120045673")]
    [InlineData("0228713400")]
    public void TaxNumbersWithTheRightCheckDigitAreValid(string number)
    {
        Assert.True(ZaIdNumbers.IsValidTaxNumber(number));
    }

    [Theory]
    [InlineData("0001339051")]
    [InlineData("4001339050")]
    [InlineData("4001339052")]
    [InlineData("7230767891")]
    [InlineData("000133905")]
    [InlineData("")]
    [InlineData(null)]
    public void TaxNumbersThatFailTheCheckOrStartWrongAreInvalid(string? number)
    {
        Assert.False(ZaIdNumbers.IsValidTaxNumber(number));
    }

    [Fact]
    public void PayeReferencesAreCheckedWithTheirFirstDigitReadAsFour()
    {
        Assert.True(ZaIdNumbers.IsValidPayeReference("7230767891"));
        Assert.False(ZaIdNumbers.IsValidPayeReference("7230767892"));
        Assert.False(ZaIdNumbers.IsValidPayeReference("L230767891"));
        Assert.False(ZaIdNumbers.IsValidPayeReference(null));
    }

    [Fact]
    public void SdlAndSarsUifReferencesAreCheckedWithTheirLetterReadAsFour()
    {
        Assert.True(ZaIdNumbers.IsValidSdlReference("L230767891"));
        Assert.False(ZaIdNumbers.IsValidSdlReference("L230767892"));
        Assert.False(ZaIdNumbers.IsValidSdlReference("U230767891"));
        Assert.True(ZaIdNumbers.IsValidSarsUifReference("U230767891"));
        Assert.False(ZaIdNumbers.IsValidSarsUifReference("U230767892"));
        Assert.False(ZaIdNumbers.IsValidSarsUifReference("7230767891"));
    }

    [Theory]
    [InlineData("2648757")]
    [InlineData("264875/7")]
    [InlineData("1234567/8")]
    [InlineData("12345678")]
    public void LabourUifReferencesAsPrintedAreAccepted(string number)
    {
        Assert.True(ZaIdNumbers.IsValidLabourUifReference(number));
    }

    [Theory]
    [InlineData("2648758")]
    [InlineData("264875/8")]
    [InlineData("26487/57")]
    [InlineData("264875")]
    [InlineData("123456789")]
    [InlineData("")]
    [InlineData(null)]
    public void LabourUifReferencesThatFailTheCheckOrShapeAreRefused(string? number)
    {
        Assert.False(ZaIdNumbers.IsValidLabourUifReference(number));
    }

    [Fact]
    public void TheUifFileCarriesTheReferenceZeroFilledToNineDigits()
    {
        Assert.Equal("002648757", ZaIdNumbers.LabourUifFileReference("264875/7"));
        Assert.Equal("012345678", ZaIdNumbers.LabourUifFileReference("1234567/8"));
    }

    [Fact]
    public void TheUifFileNameIsTheLastEightDigitsAndAThreeDigitFileNumber()
    {
        Assert.Equal("02648757.010", ZaIdNumbers.LabourUifFileName("264875/7", 10));
        Assert.Equal("12345678.003", ZaIdNumbers.LabourUifFileName("1234567/8", 3));
    }
}
