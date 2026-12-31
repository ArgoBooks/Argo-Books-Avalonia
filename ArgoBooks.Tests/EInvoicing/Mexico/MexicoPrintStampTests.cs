using System.Text;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The stamped CFDI reader: the TimbreFiscalDigital and Comprobante values, the cadena original of Anexo 20 rubro III.B and the QR address of rubro I.D.</summary>
public class MexicoPrintStampTests
{
    /// <summary>The issuer's made-up seal in the fixture, which SelloCFD repeats.</summary>
    internal const string Seal =
        "L5yvJRN6VCmZHww8OhHQXiFXNl8PH25mOKDnbl+WG5vBaqxYWGbOP4ZIuLMdaa1ZuS5dA6a6h4bMdZp6LrWFgoLM01nyOO3bexaWmsVQUo3pz+KLm4O6wN4+rrKF2lJWfGEMXX5/bfZ1YGZR2PWpjYFg6hD4C9Y3Ogf6I0WwtbRMIeagoPvDGF/cylRwNHpEvNounAe3Ji1II0CNWIfTsRZY5oMgaTDRu/eu9mgEGCCfaLqbR9nojSqM6eZCu3E1rCBo1z9ojDONIfiwhbuAl20fPHyksSEFyfaDckfse7sBWhwgBhyNZAmSCGaSCnq165YCO0Hqt/YvOCTzwkh+Yw==";

    internal const string SatSeal =
        "7h/B/1xirVI6+sRT48kMvOaG9iUbNxtUehJaCtvtzS4P5dhmoZArPp+ay1WNl/x1A3J6IhVm/Se8xuZKu+dxOLuSG5Tppr9QAny3Tl7QvwWENrRLLUIp7ifIoz7Ai61JRzl6D9obIcSf0EfoVET8PiBd1Ks+5cv+G7lilfrHPq1FZIlfJQGUWb8qammxp/Wrbw7ZFG5Xgumnfv6iiGZxA2sn2SS4BFqODJhYOwqB6+8s8FqhEXO2TKWXswu4JdhbdOLvVTZt0FnmiwqNZTnpbVxWcc4D1Y8ld2jvj9WuthLcRv2B+v7aacxJO/8IbcG8MTgjre56ug7rrrlYppPGOQ==";

    internal const string Uuid = "5F3A9C21-7B4D-4E8A-9C61-2D7E8F1A4B30";

    internal const string OriginalString =
        "||1.1|" + Uuid + "|2026-12-14T11:32:08|AAA010101AAA|" + Seal + "|00001000000712345678||";

    internal const string VerificationUrl =
        "https://verificacfdi.facturaelectronica.sat.gob.mx/default.aspx?id=" + Uuid + "&re=EKU9003173C9&rr=URE180429TM6&tt=58000.0&fe=wkh+Yw==";

    internal static byte[] Fixture() => File.ReadAllBytes(EInvoiceTestData.Fixture("Mexico", "Print", "stamped-invoice.xml"));

    /// <summary>The fixture with some of its text replaced, for a variant such as another currency.</summary>
    internal static byte[] Fixture(params (string From, string To)[] changes)
    {
        var xml = Encoding.UTF8.GetString(Fixture());
        foreach (var (from, to) in changes)
        {
            Assert.Contains(from, xml);
            xml = xml.Replace(from, to);
        }
        return Encoding.UTF8.GetBytes(xml);
    }

    private static string Tfd(string attributes) =>
        $"""<cfdi:Comprobante xmlns:cfdi="http://www.sat.gob.mx/cfd/4" Version="4.0"><cfdi:Complemento><tfd:TimbreFiscalDigital xmlns:tfd="http://www.sat.gob.mx/TimbreFiscalDigital" {attributes}/></cfdi:Complemento></cfdi:Comprobante>""";

    [Fact]
    public void TheFixture_ReadsItsStampAndTheComprobanteItIsOn()
    {
        var stamp = CfdiStamp.Read(Fixture())!;

        Assert.Equal(("1.1", Uuid, "2026-12-14T11:32:08", "AAA010101AAA", null), (stamp.Version, stamp.Uuid, stamp.StampedAt, stamp.ProviderRfc, stamp.Legend));
        Assert.Equal((Seal, SatSeal, "00001000000712345678"), (stamp.CfdSeal, stamp.SatSeal, stamp.SatCertificateNumber));
        Assert.Equal(("00001000000512345678", "2026-12-14T11:31:40", Seal), (stamp.IssuerCertificateNumber, stamp.IssuedAt, stamp.Seal));
        Assert.Equal(("I", "58000.00", "MXN", null), (stamp.Type, stamp.Total, stamp.Currency, stamp.ExchangeRate));
        Assert.Equal(("03", "PUE", "44100"), (stamp.PaymentForm, stamp.PaymentMethod, stamp.PlaceOfIssue));
        Assert.Equal(("EKU9003173C9", "601"), (stamp.IssuerRfc, stamp.IssuerRegimen));
        Assert.Equal(("URE180429TM6", "601", "47600", "G03"), (stamp.ReceiverRfc, stamp.ReceiverRegimen, stamp.ReceiverPostalCode, stamp.Use));
        Assert.Empty(stamp.Relations);
        Assert.Equal(new DateTime(2026, 12, 14, 11, 32, 8), stamp.StampedOn);
    }

    [Fact]
    public void TheCadenaOriginal_JoinsTheStampsFieldsInAnexo20sOrder()
    {
        Assert.Equal(OriginalString, CfdiStamp.Read(Fixture())!.OriginalString);
    }

    [Fact]
    public void TheCadenaOriginal_MatchesAnexo20sOwnExample()
    {
        // Anexo 20 rubro III.B.b's example, with the line breaks the DOF page put inside the seal and the certificate number taken out.
        const string sealCfd = "iYyIk1MtEPzTxY3h57kYJnEXNae9lvLMgAq3jGMePsDtEOF6XLWbrV2GL/2TX00vP2+YsPN+5UmyRdzMLZGEfESiNQF9fotNbtA487dWnCf5pUu0ikVpgHvpY7YoA4Lb1D/JWc+zntkgW+Ig49WnlKyXi0LOlBOVuxckDb7Eax4=";
        var xml = Tfd($"""Version="1.1" UUID="ad662d33-6934-459c-a128-bdf0393e0f44" FechaTimbrado="2001-12-17T09:30:47" RfcProvCertif="AAA010802QT9" Leyenda="ValorDelAtributoLeyenda" SelloCFD="{sealCfd}" NoCertificadoSAT="12345678901234567890" SelloSAT="c2VsbG8=" """);

        var stamp = CfdiStamp.Read(Encoding.UTF8.GetBytes(xml))!;

        Assert.Equal($"||1.1|ad662d33-6934-459c-a128-bdf0393e0f44|2001-12-17T09:30:47|AAA010802QT9|ValorDelAtributoLeyenda|{sealCfd}|12345678901234567890||",
            stamp.OriginalString);
    }

    [Fact]
    public void TheCadenaOriginal_CollapsesSpaces_AndLeavesOutALegendTheStampHasNot()
    {
        var withLegend = Tfd("""Version="1.1" UUID="ad662d33-6934-459c-a128-bdf0393e0f44" FechaTimbrado="2001-12-17T09:30:47" RfcProvCertif="AAA010802QT9" Leyenda="  Aviso    del   SAT  " SelloCFD="QUJD" NoCertificadoSAT="12345678901234567890" SelloSAT="REVG" """);
        var withoutLegend = Tfd("""Version="1.1" UUID="ad662d33-6934-459c-a128-bdf0393e0f44" FechaTimbrado="2001-12-17T09:30:47" RfcProvCertif="AAA010802QT9" SelloCFD="QUJD" NoCertificadoSAT="12345678901234567890" SelloSAT="REVG" """);

        Assert.Equal("||1.1|ad662d33-6934-459c-a128-bdf0393e0f44|2001-12-17T09:30:47|AAA010802QT9|Aviso del SAT|QUJD|12345678901234567890||",
            CfdiStamp.Read(Encoding.UTF8.GetBytes(withLegend))!.OriginalString);
        Assert.Equal("||1.1|ad662d33-6934-459c-a128-bdf0393e0f44|2001-12-17T09:30:47|AAA010802QT9|QUJD|12345678901234567890||",
            CfdiStamp.Read(Encoding.UTF8.GetBytes(withoutLegend))!.OriginalString);
    }

    [Fact]
    public void TheQrAddress_HoldsTheFolioFiscalBothRfcsTheTotalAndTheSealsLastEightCharacters()
    {
        Assert.Equal(VerificationUrl, CfdiStamp.Read(Fixture())!.VerificationUrl);
    }

    [Fact]
    public void TheQrAddress_ForAnexo20sExample_DropsTheZerosThatCarryNoValue()
    {
        var xml = """
            <cfdi:Comprobante xmlns:cfdi="http://www.sat.gob.mx/cfd/4" Version="4.0" Total="14300.00" Sello="QUJDREVGR0hJSktMrH8/bw==">
              <cfdi:Emisor Rfc="VISM990101474" RegimenFiscal="612"/>
              <cfdi:Receptor Rfc="XAXX010101000" RegimenFiscalReceptor="616" UsoCFDI="S01"/>
              <cfdi:Complemento>
                <tfd:TimbreFiscalDigital xmlns:tfd="http://www.sat.gob.mx/TimbreFiscalDigital" Version="1.1" UUID="5803EB8D-81CD-4557-8719-26632D2FA434" FechaTimbrado="2026-12-14T10:00:00" RfcProvCertif="AAA010101AAA" SelloCFD="QUJDREVGR0hJSktMrH8/bw==" NoCertificadoSAT="00001000000712345678" SelloSAT="REVG"/>
              </cfdi:Complemento>
            </cfdi:Comprobante>
            """;

        Assert.Equal("https://verificacfdi.facturaelectronica.sat.gob.mx/default.aspx?id=5803EB8D-81CD-4557-8719-26632D2FA434&re=VISM990101474&rr=XAXX010101000&tt=14300.0&fe=rH8/bw==",
            CfdiStamp.Read(Encoding.UTF8.GetBytes(xml))!.VerificationUrl);
    }

    [Theory]
    [InlineData("58000.00", "58000.0")]
    [InlineData("0000014300.000000", "14300.0")]
    [InlineData("1160.50", "1160.5")]
    [InlineData("1234.123456", "1234.123456")]
    [InlineData("0.00", "0.0")]
    public void TheQrTotal_KeepsOneDecimalAndNoZerosWithoutValue(string total, string printed) =>
        Assert.Equal(printed, CfdiStamp.QrTotal(total));

    [Fact]
    public void AnRfcWithAnAmpersand_StaysOneValueInTheQrAddress()
    {
        var xml = Fixture(("Rfc=\"URE180429TM6\"", "Rfc=\"M&amp;A180429TM6\""));

        Assert.Contains("&rr=M%26A180429TM6&tt=", CfdiStamp.Read(xml)!.VerificationUrl);
    }

    [Fact]
    public void ACfdiWithoutItsStamp_OrAnotherFile_IsNoStamp()
    {
        var unstamped = Fixture(("tfd:TimbreFiscalDigital", "tfd:Otro"));

        Assert.Null(CfdiStamp.Read(unstamped));
        Assert.Null(CfdiStamp.Read("""{"id":"fapi_1"}"""u8.ToArray()));
        Assert.Null(CfdiStamp.Read("""<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"/>"""u8.ToArray()));
        Assert.Null(CfdiStamp.Read(Fixture(("SelloSAT=\"", "SelloOtro=\""))));
    }

    [Fact]
    public void ARecordsStamp_IsItsLatestCfdiReceipt()
    {
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Mexico, File = """{"customer":"x"}"""u8.ToArray() };
        Assert.Null(CfdiStamp.Of(record));

        record.Receipts.Add(new EInvoiceReceipt { Kind = "Acuse", FileName = "acuse.xml", Content = Fixture() });
        record.Receipts.Add(new EInvoiceReceipt { Kind = CfdiStamp.ReceiptKind, FileName = "empty.xml", Content = [] });
        Assert.Null(CfdiStamp.Of(record));

        record.Receipts.Add(new EInvoiceReceipt { Kind = CfdiStamp.ReceiptKind, FileName = "A-0041.xml", Content = Fixture() });
        Assert.Equal(Uuid, CfdiStamp.Of(record)!.Uuid);
        Assert.Equal("A-0041.xml", CfdiStamp.Receipt(record)!.FileName);
    }

    [Fact]
    public void AStampedCreditNote_NamesTheCfdiItRelatesTo()
    {
        var xml = Fixture(("TipoDeComprobante=\"I\"", "TipoDeComprobante=\"E\""),
            ("  <cfdi:Emisor", "  <cfdi:CfdiRelacionados TipoRelacion=\"01\"><cfdi:CfdiRelacionado UUID=\"C81D2E6F-4A93-4B7C-8E05-91F3A6D2B7E4\"/></cfdi:CfdiRelacionados>\n  <cfdi:Emisor"));

        var stamp = CfdiStamp.Read(xml)!;

        Assert.Equal("E", stamp.Type);
        var relation = Assert.Single(stamp.Relations);
        Assert.Equal("01", relation.Relationship);
        Assert.Equal(["C81D2E6F-4A93-4B7C-8E05-91F3A6D2B7E4"], relation.Uuids);
    }
}
