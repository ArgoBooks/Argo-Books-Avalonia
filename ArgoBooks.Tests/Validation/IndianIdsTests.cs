using ArgoBooks.Core.Validation;
using Xunit;

namespace ArgoBooks.Tests.Validation;

public class IndianIdsTests
{
    #region GSTIN

    // The sample company, its customers and suppliers, plus the example python-stdnum documents.
    [Theory]
    [InlineData("27AKXPD4821M1ZM", "27", "AKXPD4821M")]
    [InlineData("27AAKFK3302L1ZA", "27", "AAKFK3302L")]
    [InlineData("27AAJFC8821P1ZT", "27", "AAJFC8821P")]
    [InlineData("30AACCG4410H1ZB", "30", "AACCG4410H")]
    [InlineData("24AAGFG1180Q1Z6", "24", "AAGFG1180Q")]
    [InlineData("27ABMPM5521C1ZT", "27", "ABMPM5521C")]
    [InlineData("27ACXPS9012D1Z6", "27", "ACXPS9012D")]
    [InlineData("27AAEFP7743N1ZM", "27", "AAEFP7743N")]
    [InlineData("24AAHFA2290R1Z4", "24", "AAHFA2290R")]
    [InlineData("27AAFFJ6610B1ZS", "27", "AAFFJ6610B")]
    [InlineData("27AAPFU0939F1ZV", "27", "AAPFU0939F")]
    public void SampleGstinsPass(string gstin, string stateCode, string pan)
    {
        var result = IndianIds.CheckGstin(gstin);

        Assert.Equal(GstinIssue.None, result.Issue);
        Assert.True(result.IsValid);
        Assert.Equal(stateCode, result.State?.Code);
        Assert.Equal(pan, result.Pan);
    }

    // Worked by hand for 27AKXPD4821M1Z: each character's value is doubled at every second place, products of 36 or more add their two base-36 digits, the total is 158, and 36 - (158 mod 36) = 22, which is M.
    [Theory]
    [InlineData("27AKXPD4821M1Z", 'M')]
    [InlineData("27AAKFK3302L1Z", 'A')]
    [InlineData("27AAJFC8821P1Z", 'T')]
    [InlineData("30AACCG4410H1Z", 'B')]
    [InlineData("24AAGFG1180Q1Z", '6')]
    [InlineData("27ABMPM5521C1Z", 'T')]
    [InlineData("27AAFFJ6610B1Z", 'S')]
    public void CheckCharacterFollowsTheGstnSum(string first14, char expected)
    {
        Assert.Equal(expected, IndianIds.GstinCheckCharacter(first14));
    }

    [Fact]
    public void EveryOneCharacterTypingMistakeIsCaught()
    {
        const string gstin = "27AKXPD4821M1ZM";
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        for (var i = 0; i < gstin.Length; i++)
        {
            foreach (var c in alphabet)
            {
                if (c == gstin[i]) continue;
                var typo = gstin[..i] + c + gstin[(i + 1)..];
                Assert.False(IndianIds.CheckGstin(typo).IsValid, typo);
            }
        }
    }

    [Fact]
    public void GstinIsReadWithoutSpacesOrCase()
    {
        var result = IndianIds.CheckGstin("  27akxpd4821m 1zm ");

        Assert.True(result.IsValid);
        Assert.Equal("27AKXPD4821M1ZM", IndianIds.Clean("  27akxpd4821m 1zm "));
    }

    // Overseas online services, UN bodies and embassies, government tax deductors and e-commerce operators hold GSTINs not built on a PAN.
    [Theory]
    [InlineData("9917SGP29001OST", null)]
    [InlineData("0717UNO00157UNO", "07")]
    [InlineData("27PNED12345F1DA", "27")]
    [InlineData("27AKXPD4821M1CX", "27")]
    [InlineData("97AKXPD4821M1ZF", "97")]
    public void OtherKindsOfGstinPass(string gstin, string? stateCode)
    {
        var result = IndianIds.CheckGstin(gstin);

        Assert.True(result.IsValid);
        Assert.Equal(stateCode, result.State?.Code);
    }

    [Fact]
    public void OnlyGstinsBuiltOnAPanCarryOne()
    {
        Assert.Null(IndianIds.CheckGstin("9917SGP29001OST").Pan);
        Assert.Null(IndianIds.CheckGstin("27PNED12345F1DA").Pan);
        Assert.Equal("AKXPD4821M", IndianIds.CheckGstin("27AKXPD4821M1CX").Pan);
    }

    [Theory]
    [InlineData(null, GstinIssue.Missing)]
    [InlineData("  ", GstinIssue.Missing)]
    [InlineData("27AKXPD4821M1Z", GstinIssue.WrongLength)]
    [InlineData("27AKXPD4821M1ZMM", GstinIssue.WrongLength)]
    [InlineData("00AKXPD4821M1Z2", GstinIssue.BadStateCode)]
    [InlineData("25AKXPD4821M1ZQ", GstinIssue.BadStateCode)]
    [InlineData("28AKXPD4821M1ZK", GstinIssue.BadStateCode)]
    [InlineData("96AKXPD4821M1ZH", GstinIssue.BadStateCode)]
    [InlineData("99AKXPD4821M1ZB", GstinIssue.BadStateCode)]
    [InlineData("AKXPD4821M1ZM27", GstinIssue.BadStateCode)]
    [InlineData("27AKXPD48211ZMM", GstinIssue.BadPan)]
    [InlineData("27AKX-D4821M1ZM", GstinIssue.BadPan)]
    [InlineData("27AKXPD4821M0ZN", GstinIssue.BadPattern)]
    [InlineData("27AKXPD4821M12H", GstinIssue.BadPattern)]
    [InlineData("27AKXPD4821M1Z6", GstinIssue.BadCheckCharacter)]
    [InlineData("27AAKFK3302L1Z9", GstinIssue.BadCheckCharacter)]
    public void GstinNamesItsFirstProblem(string? gstin, GstinIssue expected)
    {
        Assert.Equal(expected, IndianIds.CheckGstin(gstin).Issue);
    }

    [Theory]
    [InlineData("27AKXPD4821M1ZM", "AKXPD4821M", GstinIssue.None)]
    [InlineData("27AKXPD4821M1ZM", "akxpd4821m", GstinIssue.None)]
    [InlineData("27AKXPD4821M1ZM", "", GstinIssue.None)]
    [InlineData("27AKXPD4821N1ZK", "AKXPD4821M", GstinIssue.NotYourPan)]
    [InlineData("27AKXPD4821N1ZM", "AKXPD4821M", GstinIssue.NotYourPan)]
    [InlineData("27PNED12345F1DA", "AKXPD4821M", GstinIssue.NotYourPan)]
    [InlineData("9917SGP29001OST", "AKXPD4821M", GstinIssue.NotYourPan)]
    public void OwnGstinMustHoldTheCompanysPan(string gstin, string ownPan, GstinIssue expected)
    {
        Assert.Equal(expected, IndianIds.CheckGstin(gstin, ownPan).Issue);
    }

    [Fact]
    public void EveryGstinProblemHasAMessage()
    {
        foreach (var issue in Enum.GetValues<GstinIssue>().Where(i => i is not (GstinIssue.None or GstinIssue.Missing)))
            Assert.False(string.IsNullOrEmpty(IndianIds.MessageFor(issue)), issue.ToString());

        Assert.Null(IndianIds.MessageFor(GstinIssue.None));
        Assert.Equal("Characters 3 to 12 should be your PAN, {0}.", IndianIds.MessageFor(GstinIssue.NotYourPan));
    }

    #endregion

    #region PAN and TAN

    [Theory]
    [InlineData("AKXPD4821M")]
    [InlineData("AWZPS7711K")]
    [InlineData("ALQPB3306H")]
    [InlineData("AAFFJ6610B")]
    [InlineData("BQKPK7723L")]
    [InlineData(" akxpd4821m ")]
    public void SamplePansPass(string pan)
    {
        Assert.True(IndianIds.IsPan(pan));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AKXPD4821")]
    [InlineData("AKXPD4821MM")]
    [InlineData("AKXP04821M")]
    [InlineData("AKXPD48210")]
    [InlineData("1KXPD4821M")]
    [InlineData("PNED12345F")]
    public void MisshapenPansFail(string? pan)
    {
        Assert.False(IndianIds.IsPan(pan));
    }

    [Theory]
    [InlineData("AKXPD4821M", "Individual")]
    [InlineData("AAFFJ6610B", "Firm or LLP")]
    [InlineData("AACCG4410H", "Company")]
    [InlineData("AAAHK1234L", "HUF")]
    [InlineData("AAAJK1234L", "Artificial juridical person")]
    [InlineData("AAAGK1234L", "Government")]
    [InlineData("AAAXK1234L", null)]
    [InlineData("AKX", null)]
    public void FourthCharacterSaysWhoHoldsThePan(string pan, string? holder)
    {
        Assert.Equal(holder, IndianIds.PanHolder(pan));
    }

    [Theory]
    [InlineData("PNED12345F", true)]
    [InlineData("pned12345f", true)]
    [InlineData("PNED1234F", false)]
    [InlineData("PNE123456F", false)]
    [InlineData("AKXPD4821M", false)]
    [InlineData("", false)]
    public void TanIsFourLettersFiveDigitsAndALetter(string tan, bool expected)
    {
        Assert.Equal(expected, IndianIds.IsTan(tan));
    }

    #endregion

    #region Bank, UPI and payroll numbers

    [Theory]
    [InlineData("HDFC0000123", true)]
    [InlineData("hdfc0000123", true)]
    [InlineData("SBIN0RRDCGB", true)]
    [InlineData("HDFC1000123", false)]
    [InlineData("HDFC000012", false)]
    [InlineData("HDF00000123", false)]
    [InlineData("", false)]
    public void IfscIsFourLettersAZeroAndSixMore(string ifsc, bool expected)
    {
        Assert.Equal(expected, IndianIds.IsIfsc(ifsc));
    }

    [Theory]
    [InlineData("deshmukhhome@hdfcbank", true)]
    [InlineData("9822045123@ybl", true)]
    [InlineData("anil.deshmukh-1_pune@okicici", true)]
    [InlineData(" shop@kotak811 ", true)]
    [InlineData("deshmukhhome", false)]
    [InlineData("deshmukh home@hdfcbank", false)]
    [InlineData("deshmukhhome@hdfc.bank", false)]
    [InlineData("@hdfcbank", false)]
    [InlineData("deshmukhhome@", false)]
    [InlineData("a@b@hdfcbank", false)]
    [InlineData("", false)]
    public void UpiIdIsANameAtABank(string upiId, bool expected)
    {
        Assert.Equal(expected, IndianIds.IsUpiId(upiId));
    }

    [Theory]
    [InlineData("101876543210", true)]
    [InlineData("100987654321", true)]
    [InlineData("1018 7654 3210", true)]
    [InlineData("10187654321", false)]
    [InlineData("1018765432100", false)]
    [InlineData("10187654321A", false)]
    [InlineData("", false)]
    public void UanIsTwelveDigits(string uan, bool expected)
    {
        Assert.Equal(expected, IndianIds.IsUan(uan));
    }

    [Theory]
    [InlineData("3415678901", true)]
    [InlineData("3412345678", true)]
    [InlineData("341567890", false)]
    [InlineData("34156789012", false)]
    [InlineData("341567890X", false)]
    [InlineData("", false)]
    public void EsiNumberIsTenDigits(string number, bool expected)
    {
        Assert.Equal(expected, IndianIds.IsEsiNumber(number));
    }

    #endregion
}
