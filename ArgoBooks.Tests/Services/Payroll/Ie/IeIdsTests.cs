using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>PPSNs and employer registration numbers pass on Revenue's check letter, Employment IDs and IBANs on their shape, and the masks show only what the tables may.</summary>
public class IeIdsTests
{
    [Theory]
    [InlineData("1234567T")]
    [InlineData("1234567FA")]
    [InlineData("0000001B")]
    [InlineData("0000002D")]
    [InlineData("0000003F")]
    [InlineData("0000004H")]
    [InlineData("0000009R")]
    [InlineData(" 1234567t ")]
    [InlineData("1234567 FA")]
    public void RevenuesPublishedNumbers_Pass(string number)
    {
        Assert.True(IeIds.IsPpsn(number));
        Assert.True(IeIds.IsEmployerNumber(number));
    }

    [Theory]
    [InlineData("1234567A")]
    [InlineData("1234567FB")]
    [InlineData("0000003G")]
    [InlineData("123456T")]
    [InlineData("12345678T")]
    [InlineData("1234567")]
    [InlineData("1234567TXY")]
    [InlineData("1234567X")]
    [InlineData("")]
    [InlineData(null)]
    public void AWrongLetterOrShape_Fails(string? number)
    {
        Assert.False(IeIds.IsPpsn(number));
        Assert.False(IeIds.IsEmployerNumber(number));
    }

    [Fact]
    public void TheCheckLetter_WeighsTheDigitsAndTheSecondLetter()
    {
        // 1x8 + 2x7 + 3x6 + 4x5 + 5x4 + 6x3 + 7x2 = 112, and A adds 9: 121 leaves 6 over 23, which is F.
        Assert.Equal('T', IeIds.CheckLetter("1234567"));
        Assert.Equal('F', IeIds.CheckLetter("1234567", 'A'));
        Assert.Equal('O', IeIds.CheckLetter("1234567", 'B'));
        Assert.Equal('W', IeIds.CheckLetter("0000000"));
    }

    [Fact]
    public void AnOldStyleWSecondLetter_CountsForNothing()
    {
        Assert.Equal(IeIds.CheckLetter("1234567"), IeIds.CheckLetter("1234567", 'W'));
        Assert.True(IeIds.IsPpsn("1234567TW"));
    }

    [Fact]
    public void TheShape_IsSevenDigitsAndOneOrTwoLetters()
    {
        Assert.True(IeIds.HasNumberShape("1234567A"));
        Assert.True(IeIds.HasNumberShape("1234567AB"));
        Assert.False(IeIds.HasNumberShape("A1234567"));
        Assert.Equal("1234567FA", IeIds.Normalize(" 1234567 fa "));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("EMP_01-A", true)]
    [InlineData("ABCDEFGHIJ0123456789", true)]
    [InlineData("ABCDEFGHIJ01234567890", false)]
    [InlineData("", false)]
    [InlineData("a b", false)]
    [InlineData("x.y", false)]
    [InlineData(null, false)]
    public void AnEmploymentId_IsUpToTwentyLettersDigitsUnderscoresAndHyphens(string? id, bool valid)
    {
        Assert.Equal(valid, IeIds.IsEmploymentId(id));
    }

    [Theory]
    [InlineData("IE29 AIBK 9311 5212 3456 78", true)]
    [InlineData("IE29AIBK93115212345678", true)]
    [InlineData("ie29aibk93115212345678", true)]
    [InlineData("GB82 WEST 1234 5698 7654 32", true)]
    [InlineData("IE29AIBK93115212345679", false)]
    [InlineData("IE29AIBK9311521234567", false)]
    [InlineData("IE29", false)]
    [InlineData("", false)]
    public void AnIban_PassesOnItsCheckDigits(string iban, bool valid)
    {
        Assert.Equal(valid, IeIds.IsIban(iban));
    }

    [Fact]
    public void TheMasks_ShowOnlyTheEnds()
    {
        Assert.Equal("*****03F", IeIds.MaskPpsn("0000003F"));
        Assert.Equal("*****7FA", IeIds.MaskPpsn("1234567FA"));
        Assert.Equal(string.Empty, IeIds.MaskPpsn(""));
        Assert.Equal("IE29 \u00B7\u00B7\u00B7\u00B7 5678", IeIds.MaskIban("IE29 AIBK 9311 5212 3456 78"));
        Assert.Equal(string.Empty, IeIds.MaskIban(null));
    }

    [Fact]
    public void TheEmployerReference_IsArgoAndTheNumber()
    {
        Assert.Equal("ARGO-8", IeIds.EmployerReference(8));
    }
}
