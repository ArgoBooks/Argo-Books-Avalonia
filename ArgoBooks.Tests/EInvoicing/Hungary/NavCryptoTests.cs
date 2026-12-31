using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Nav;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Hungary;

public sealed partial class NavCryptoTests
{
    [Theory]
    [InlineData("", "A69F73CCA23A9AC5C8B567DC185A756E97C982164FE25859E0D1DCC1475C80A615B2123AF1F5F94C11E3E9402C3AC558F500199D95B6D3E301758586281DCD26")]
    [InlineData("abc", "B751850B1A57168A5693CD924B6B096E08F621827444F70D884F5D0240D2712E10E116E9192AF3C91A7EC57647E3934057340B4CF408D5A56592F8274EEC53F0")]
    public void Sha3_MatchesTheFipsVectors(string text, string expected) => Assert.Equal(expected, NavCrypto.Sha3(text));

    [Theory]
    [InlineData(0)]
    [InlineData(71)]
    [InlineData(72)]
    [InlineData(73)]
    [InlineData(144)]
    [InlineData(1000)]
    public void Sha3_MatchesTheSystemOnEveryBlockBoundary(int length)
    {
        var data = Enumerable.Range(0, length).Select(i => (byte)(i * 31 + 7)).ToArray();
        if (SHA3_512.IsSupported)
            Assert.Equal(SHA3_512.HashData(data), Sha3_512.Hash(data));
        Assert.Equal(64, Sha3_512.Hash(data).Length);
    }

    [Fact]
    public void PasswordHash_IsUpperCaseSha512()
    {
        Assert.Equal("DDAF35A193617ABACC417349AE20413112E6FA4E89A97EA20A9EEEE64B55D39A2192992A274FC1A836BA3C23A3FEEBBD454D4423643CE80E2A9AC94FA54CA49F",
            NavCrypto.PasswordHash("abc"));
    }

    /// <summary>The example the interface specification works through in section 1.5.2, with two operations.</summary>
    [Fact]
    public void RequestSignature_MatchesTheSpecificationsWorkedExample()
    {
        Assert.Equal("4317798460962869BC67F07C48EA7E4A3AFA301513CEB87B8EB94ECF92BC220A89C480F87F0860E85E29A3B6C0463D4F29712C5AD48104A6486CE839DC2F24CB",
            NavCrypto.Sha3("CREATE" + "QWJjZDEyMzQ="));
        Assert.Equal("A881218238933F6FFB9E167445CB4DAA9749BCF484FDE48AB7649FD25E8B634A4736A65A7C4A8E2831119F739837E006566F97370415AAD55E268605206F2A6C",
            NavCrypto.Sha3("MODIFY" + "RGNiYTQzMjE="));

        var signature = NavCrypto.RequestSignature("TSTKFT1222564", new DateTime(2017, 12, 30, 18, 25, 45, DateTimeKind.Utc), "ce-8f5e-215119fa7dd621DLMRHRLH2S",
            [("CREATE", "QWJjZDEyMzQ="), ("MODIFY", "RGNiYTQzMjE=")]);

        Assert.Equal("60BC80609EE3B8F42FE904200A49A1921A1DADA08D55319ACD40C59F626514B74EEA49011D372600A10DBCF8199D590DA9C2841D987308F2D83DAE17C2470C42", signature);
    }

    public static TheoryData<string> Samples() => [.. Directory.EnumerateFiles(NavTestKit.Fixture("Api"), "*.xml").Select(f => Path.GetFileName(f)).Order()];

    /// <summary>Each of NAV's official request samples carries its signing key in a comment; the signature Argo works out must match the sample's.</summary>
    [Theory]
    [MemberData(nameof(Samples))]
    public void RequestSignature_MatchesEachOfficialSample(string file)
    {
        var text = File.ReadAllText(NavTestKit.Fixture("Api", file));
        var root = XDocument.Parse(text).Root!;
        var requestId = root.Descendants(NavXml.CommonNs + "requestId").Single().Value;
        var timestamp = DateTime.Parse(root.Descendants(NavXml.CommonNs + "timestamp").Single().Value, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        var signKey = SignKey().Match(text).Groups[1].Value;
        var operations = root.Descendants(NavXml.ApiNs + "invoiceOperation").Where(e => e.Element(NavXml.ApiNs + "invoiceData") != null)
            .Select(e => (e.Element(NavXml.ApiNs + "invoiceOperation")!.Value, e.Element(NavXml.ApiNs + "invoiceData")!.Value.Trim()))
            .Concat(root.Descendants(NavXml.ApiNs + "annulmentOperation").Where(e => e.Element(NavXml.ApiNs + "invoiceAnnulment") != null)
                .Select(e => (e.Element(NavXml.ApiNs + "annulmentOperation")!.Value, e.Element(NavXml.ApiNs + "invoiceAnnulment")!.Value.Trim())))
            .ToList();

        var signature = NavCrypto.RequestSignature(requestId, timestamp, signKey, operations);

        Assert.Equal(root.Descendants(NavXml.CommonNs + "requestSignature").Single().Value.Trim(), signature);
    }

    [Fact]
    public void TheManageInvoiceSample_HashesEachOperationAsItsCommentsSay()
    {
        var text = File.ReadAllText(NavTestKit.Fixture("Api", "manageInvoice.xml"));
        var hashes = IndexHash().Matches(text).Select(m => m.Groups[1].Value).ToList();
        var operations = XDocument.Parse(text).Descendants(NavXml.ApiNs + "invoiceData")
            .Select(e => NavCrypto.Sha3(e.Parent!.Element(NavXml.ApiNs + "invoiceOperation")!.Value + e.Value.Trim())).ToList();

        Assert.Equal(3, hashes.Count);
        Assert.Equal(hashes, operations);
    }

    [Fact]
    public void Token_DecryptsWithTheExchangeKey()
    {
        var encoded = NavCrypto.EncryptToken(NavTestKit.Token, NavTestKit.ExchangeKey);

        Assert.Equal(NavTestKit.Token, NavCrypto.DecryptToken(encoded, NavTestKit.ExchangeKey));
        Assert.NotEqual(NavTestKit.Token, Encoding.UTF8.GetString(Convert.FromBase64String(encoded)));
    }

    [Fact]
    public void MaskedTimestamp_DropsSeparatorsAndMilliseconds() =>
        Assert.Equal("20190911105531", NavCrypto.MaskedTimestamp(new DateTime(2019, 9, 11, 10, 55, 31, 440, DateTimeKind.Utc)));

    [GeneratedRegex(@"<signKey>([^<]+)</signKey>")]
    private static partial Regex SignKey();

    [GeneratedRegex(@"<(?:first|second|third)IndexHash>([0-9A-F]+)</")]
    private static partial Regex IndexHash();
}
