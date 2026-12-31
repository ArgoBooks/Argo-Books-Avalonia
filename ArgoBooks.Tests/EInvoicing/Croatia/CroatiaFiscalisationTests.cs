using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Croatian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Croatia.CroatiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Croatia;

public sealed class CroatiaFiscalisationTests
{
    [Fact]
    public void Zki_JoinsItsInputs_AsTheSpecificationsWorkedExample()
    {
        // Chapter 12.1: oib 00169331406, datVrij 01.10.2012 16:04:25, bor 12345, opp blag001, onu 11245, uir 1245.56.
        var input = CisZki.Input("00169331406", new DateTime(2012, 10, 1, 16, 4, 25), "12345", "blag001", "11245", 1245.56m);

        Assert.Equal("0016933140601.10.2012 16:04:2512345blag001112451245.56", input);
    }

    [Fact]
    public void Zki_IsTheMd5OfTheRsaSha256Signature_InLowerCaseHex()
    {
        using var key = RSA.Create(2048);
        const string input = "0016933140601.10.2012 16:04:2512345blag001112451245.56";

        var zki = CisZki.Compute(input, key);

        var expected = Convert.ToHexStringLower(MD5.HashData(key.SignData(Encoding.UTF8.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)));
        Assert.Equal(expected, zki);
        Assert.Matches("^[0-9a-f]{32}$", zki);
        Assert.Equal(zki, CisZki.Compute(input, key));
    }

    [Fact]
    public void QrCode_FollowsTheSpecificationsAddress_WithZkiOrJir()
    {
        var at = new DateTime(2021, 2, 5, 8, 1, 0);

        Assert.Equal("https://porezna.gov.hr/rn?zki=12345678123412341234123456789012&datv=20210205_0801&izn=510",
            CisZki.QrUrl(null, "12345678123412341234123456789012", at, 5.10m));
        Assert.Equal($"https://porezna.gov.hr/rn?jir={FakeCroatia.Jir}&datv=20210205_0801&izn=-1250", CisZki.QrUrl(FakeCroatia.Jir, "x", at, -12.50m));
    }

    [Theory]
    [InlineData("12345678903", true)]
    [InlineData("HR38429170652", true)]
    [InlineData("12345678901", false)]
    [InlineData("1234567890", false)]
    public void Oib_ChecksItsMod11Digit(string oib, bool valid) => Assert.Equal(valid, CroatianOib.IsValid(oib));

    [Fact]
    public void CisRequest_IsSignedWithTheFiscalCertificate_AndVerifies()
    {
        using var certificate = CroatianSigning.Load(Certificate(), Password)!;
        var document = Document(consumer: true);
        var racun = CisConsumerInvoice.Racun(document, SellerOib, true, new DateTime(2027, 3, 10, 10, 15, 30), "214", "ZG1", "1", OperatorOib, "G", "a1e6b1428f0cc755f0c82aa7a1327e35", 1m);

        var signed = CroatianSigning.SignCisRequest(CisConsumerInvoice.Request(racun, Guid.NewGuid(), new DateTime(2027, 3, 10, 10, 15, 31), late: true), certificate);

        var xml = CroatianSigning.Parse(signed);
        Assert.True(CroatianSigning.Verify(xml.DocumentElement!));
        Assert.Contains("<tns:NakDost>true</tns:NakDost>", signed);
        Assert.Contains("Algorithm=\"http://www.w3.org/2001/04/xmldsig-more#rsa-sha256\"", signed);
        Assert.Contains("URI=\"#RacunZahtjev\"", signed);
        Assert.Contains("<tns:Stopa>25.00</tns:Stopa><tns:Osnovica>100.00</tns:Osnovica><tns:Iznos>25.00</tns:Iznos>", signed);
        Assert.Contains("<tns:IznosUkupno>125.00</tns:IznosUkupno><tns:NacinPlac>G</tns:NacinPlac><tns:OibOper>38429170652</tns:OibOper>", signed);
    }

    [Fact]
    public void TamperedRequest_FailsVerification()
    {
        using var certificate = CroatianSigning.Load(Certificate(), Password)!;
        var racun = CisConsumerInvoice.Racun(Document(consumer: true), SellerOib, true, new DateTime(2027, 3, 10, 10, 15, 30), "214", "ZG1", "1", OperatorOib, "G", "zki", 1m);
        var signed = CroatianSigning.SignCisRequest(CisConsumerInvoice.Request(racun, Guid.NewGuid(), DateTime.Now, late: false), certificate);

        var xml = CroatianSigning.Parse(signed.Replace("125.00", "1.00", StringComparison.Ordinal));

        Assert.False(CroatianSigning.Verify(xml.DocumentElement!));
    }

    [Fact]
    public void ERacunRecord_IsSignedWithXades_InsideTheRequest()
    {
        using var certificate = CroatianSigning.Load(Certificate(), Password)!;
        var envelope = CroatianSigning.Soap(CisERacun.Record(Document(consumer: false), outgoing: true, OperatorOib, new DateTime(2027, 3, 10, 10, 20, 0)));

        var signed = CroatianSigning.SignXades(envelope, certificate, new DateTimeOffset(2027, 3, 10, 9, 20, 0, TimeSpan.Zero));

        var xml = CroatianSigning.Parse(signed);
        var request = (XmlElement)xml.GetElementsByTagName("EvidentirajERacunZahtjev", CisERacun.Fisk.NamespaceName)[0]!;
        Assert.Equal("Signature", request.LastChild!.LocalName);
        Assert.True(CroatianSigning.Verify(request));
        Assert.Contains("SigningCertificateV2", signed);
        Assert.Contains("<efis:vrstaERacuna>I</efis:vrstaERacuna>", signed);
        Assert.Contains("<efis:oibPorezniBroj>98765432106</efis:oibPorezniBroj>", signed);
        Assert.Contains("<efis:identifikatorKlasifikacije>62.01.11</efis:identifikatorKlasifikacije><efis:identifikatorSheme>CG</efis:identifikatorSheme>", signed);
    }

    [Fact]
    public void FinaMessage_CarriesAWsSecuritySignature_OverBodyAndTimestamp()
    {
        using var certificate = CroatianSigning.Load(Certificate(), Password)!;

        var soap = CroatianSigning.SoapWithSecurity(FinaMessages.EchoMessage(SellerOib), certificate, DateTimeOffset.UtcNow);

        var xml = CroatianSigning.Parse(soap);
        var signature = (XmlElement)xml.GetElementsByTagName("Signature", "http://www.w3.org/2000/09/xmldsig#")[0]!;
        var check = new WsuSignedXml(xml);
        check.LoadXml(signature);
        Assert.True(check.CheckSignature(certificate, verifySignatureOnly: true));
        Assert.Contains("URI=\"#Body\"", soap);
        Assert.Equal("9934:12345678903", Value(soap, "SupplierID"));
    }

    [Fact]
    public void SignedUbl_KeepsItsSignatureInUblExtensions_AndVerifies()
    {
        using var certificate = CroatianSigning.Load(Certificate(), Password)!;
        var ubl = Core.EInvoicing.Syntax.UblWriter.Write(Document(consumer: false), Core.EInvoicing.Checks.EInvoiceProfile.HrCius);

        var signed = CroatianSigning.SignUbl(ubl, certificate);

        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.Load(new MemoryStream(signed));
        Assert.Equal("UBLExtensions", xml.DocumentElement!.ChildNodes.OfType<XmlElement>().First().LocalName);
        Assert.NotEmpty(xml.GetElementsByTagName("SignatureInformation", "urn:oasis:names:specification:ubl:schema:xsd:SignatureAggregateComponents-2"));
        Assert.True(CroatianSigning.Verify(xml.DocumentElement));
    }

    [Fact]
    public void KpdList_HoldsTheOfficialSixDigitCodes()
    {
        Assert.True(KpdCodes.All.Count > 3000);
        Assert.Equal("Durum wheat", KpdCodes.Find("01.11.11")!.NameEn);
        Assert.True(KpdCodes.IsWellFormed("62.01.11"));
        Assert.False(KpdCodes.IsWellFormed("6201"));
    }

    private sealed class WsuSignedXml(XmlDocument document) : System.Security.Cryptography.Xml.SignedXml(document)
    {
        public override XmlElement? GetIdElement(XmlDocument? doc, string idValue) =>
            doc!.SelectSingleNode($"//*[@*[local-name()='Id']='{idValue}']") as XmlElement;
    }
}

[Collection(Services.EInvoicing.EInvoicingStaticsCollection.Name)]
public sealed class CroatiaModuleTests : IDisposable
{
    private readonly Services.EInvoicing.EInvoicingScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void Croatia_IsRegistered_AndStaysOffUntilTheLiveTest()
    {
        Assert.IsType<CroatiaModule>(EInvoiceModules.For(EInvoiceCountry.Croatia));
        Assert.False(EInvoicingRelease.Croatia);
    }

    [Fact]
    public void Prepare_GivesBothPartiesTheirOib_AndAnHrPaymentReference()
    {
        var data = Company();
        var document = Document(consumer: false);
        document.Country.Croatia!.OperatorMark = string.Empty;

        new CroatiaModule().Prepare(data, document);

        Assert.Equal(("9934", SellerOib), (document.Seller.ElectronicAddress!.Scheme, document.Seller.ElectronicAddress.Value));
        Assert.Equal(BuyerOib, document.Buyer.ElectronicAddress!.Value);
        Assert.Equal("HR00 214-1-1", document.PaymentInstructions[0].RemittanceInformation);
        Assert.Equal("Ana Horvat", document.Country.Croatia.OperatorMark);
        Assert.Equal("P1", document.Country.Croatia.ProcessType);
    }

    [Theory]
    [InlineData(EInvoiceTypeCodes.CreditNote, "P9")]
    [InlineData(EInvoiceTypeCodes.Corrected, "P10")]
    public void Corrections_TakeTheirProcessType(string typeCode, string process)
    {
        var document = Document(consumer: false);
        document.TypeCode = typeCode;

        new CroatiaModule().Prepare(Company(), document);

        Assert.Equal(process, document.Country.Croatia!.ProcessType);
    }

    [Fact]
    public void ConsumerInvoices_AreFiscalisedWithCis_AndWaitForTheJirBeforePrinting()
    {
        var module = new CroatiaModule();

        Assert.Equal(EInvoiceFormat.CisRacun, module.FormatFor(Company(), Document(consumer: true)));
        Assert.True(module.NeedsAnswerBeforePrinting(Company(), Document(consumer: true)));
        Assert.Null(module.CoreProfile(Company(), Document(consumer: true)));
        Assert.Equal(EInvoiceFormat.UblHrCius, module.FormatFor(Company(), Document(consumer: false)));
        Assert.False(module.NeedsAnswerBeforePrinting(Company(), Document(consumer: false)));
        Assert.Equal(EInvoiceFormat.PdfOnly, module.FormatFor(Company(consumerFiscalisation: false), Document(consumer: true)));
    }

    [Fact]
    public void Write_ForAConsumer_SignsTheZki_AndFillsTheQrCode()
    {
        var data = Company();
        var record = Record();

        var file = new CroatiaModule().Write(data, Document(consumer: true), record);

        using var certificate = CroatianSigning.Load(data.Settings.EInvoicing!.Credentials.FiscalCertificate, Password)!;
        using var key = certificate.GetRSAPrivateKey()!;
        var expected = CisZki.Compute(CisZki.Input(SellerOib, new DateTime(2027, 3, 10, 10, 15, 30), "214", "ZG1", "1", 125m), key);
        Assert.Equal(expected, record.Ids.Zki);
        Assert.Equal($"https://porezna.gov.hr/rn?zki={expected}&datv=20270310_1015&izn=12500", record.Ids.QrUrl);
        Assert.Equal(EInvoiceFormat.CisRacun, file.Format);
        Assert.Contains($"<tns:ZastKod>{expected}</tns:ZastKod>", Encoding.UTF8.GetString(file.Content));
    }

    [Fact]
    public void Write_ForABusiness_SignsTheHrCiusInvoiceWithTheFinaCertificate()
    {
        var file = new CroatiaModule().Write(Company(), Document(consumer: false), Record());

        var text = Encoding.UTF8.GetString(file.Content);
        Assert.Equal(EInvoiceFormat.UblHrCius, file.Format);
        Assert.Contains("urn:mfin.gov.hr:cius-2025:1.0", text);
        Assert.Contains("SignatureInformation", text);
    }

    [Fact]
    public void Check_AsksForWhatFiscalisationNeeds()
    {
        var data = Company();
        data.Settings.EInvoicing!.Credentials.FiscalCertificatePassword = "wrong";
        ((CroatiaEInvoiceSettings)data.Settings.EInvoicing.Croatia!).FinaAddress = null;
        var document = Document(consumer: false);
        document.Country.Croatia!.OperatorOib = "12345678901";
        document.Lines[0].Classifications = [new EInvoiceId("6201", "CG")];

        var codes = new CroatiaModule().Check(data, document).Select(p => p.Code).ToList();

        Assert.Equal(["ARGO-HR-OPERATOR", "ARGO-HR-FISCAL-CERTIFICATE", "ARGO-HR-FINA-ADDRESS", "ARGO-HR-KPD"], codes);
    }

    [Fact]
    public void ReleaseSwitchOff_TellsACroatianCompanyItsConsumerInvoicesArentFiscalised()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Croatia, false);

        Assert.True(CroatianRelease.ShowsNotice(Company()));
        Assert.False(CroatianRelease.ShowsNotice(Services.EInvoicing.EInvoicingKit.Plain("Canada")));
        Assert.True(CroatianQuotes.ShowsPaymentDetails(Company()));
    }

    [Fact]
    public async Task FiscalisedNumber_IsKept_WhenThePortalFailsAfterTheJir()
    {
        var module = _scope.Use(EInvoiceCountry.Croatia, new Services.EInvoicing.AnsweringModule(EInvoiceCountry.Croatia));
        module.Route.OnSend = (_, _) => Task.FromResult(new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, Ids = new EInvoiceIdentifiers { Jir = FakeCroatia.Jir } });
        var data = Services.EInvoicing.EInvoicingKit.Company("Croatia", EInvoiceCountry.Croatia);
        var settings = (CroatiaEInvoiceSettings)data.Settings.EInvoicing!.Ensure(EInvoiceCountry.Croatia);
        settings.CurrentPremises = "ZG1";
        settings.CurrentDevice = "1";
        var invoice = Services.EInvoicing.EInvoicingKit.Invoice(data);

        var issue = Core.EInvoicing.Issuing.EInvoiceIssuer.Begin(data, invoice)!;
        await issue.SendBeforePrintingAsync(TimeSpan.FromSeconds(5));
        var number = invoice.InvoiceNumber;
        issue.Abandon();

        Assert.True(issue.KeepsNumber);
        Assert.Equal(number, invoice.InvoiceNumber);
        var next = new Core.Services.DocumentNumbering(data, EInvoiceCountry.Croatia).Claim(Core.Models.Invoices.DocumentKind.Invoice, invoice.IssueDate,
            place: new Core.Models.Invoices.SeriesPlace("ZG1", "1"));
        Assert.NotEqual(number, next.Number);
    }
}
