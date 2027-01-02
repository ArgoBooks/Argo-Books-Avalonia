using ArgoBooks.Core.EInvoicing.Brazilian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Brazil.BrazilTestKit;

namespace ArgoBooks.Tests.EInvoicing.Brazil;

/// <summary>The DPS and the cancellation request Argo writes, checked against the official layout 1.02 schemas and the NFS-e rules.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class NfseXmlTests : IDisposable
{
    private readonly BrazilScope _scope = new();

    public void Dispose() => _scope.Dispose();

    private static readonly DateTimeOffset Now = new(2027, 4, 14, 12, 12, 0, TimeSpan.Zero);

    [Fact]
    public void RetainerDps_FollowsTheSchema_WithTheIssInTheDas()
    {
        var data = Company();
        var invoice = Invoice(data, "198", Padaria, IssueDay, 4_800m);
        var xml = NfseXml.Dps(data, BrazilModule.Facts(data, invoice, null, "198", Now)).ToString();

        Assert.Empty(SchemaErrors(xml, "DPS_v1.02.xsd"));
        Assert.Equal("DPS355030823481257600017500001000000000000198", XmlId(xml));
        Assert.Equal("2027-04-14T09:12:00-03:00", Value(xml, "dhEmi"));
        Assert.Equal("2027-04-01", Value(xml, "dCompet"));
        Assert.Equal("2", Value(xml, "tpAmb"));
        Assert.Equal("3", Value(xml, "opSimpNac"));
        Assert.Equal("1", Value(xml, "regApTribSN"));
        Assert.Equal("71184325", Value(xml, "IM"));
        Assert.Equal("170601", Value(xml, "cTribNac"));
        Assert.Equal("114061100", Value(xml, "cNBS"));
        Assert.Equal("4800.00", Value(xml, "vServ"));
        Assert.Equal("1", Value(xml, "tpRetISSQN"));
        // A Simples provider gives no rate when the ISS stays in the DAS, and never its own name or address (E0121, E0129).
        Assert.False(Has(xml, "pAliq"));
        Assert.Single(XmlNames(xml, "xNome"));
        Assert.Equal("Rua Harmonia", Value(xml, "xLgr"));
        Assert.Equal("412", Value(xml, "nro"));
        Assert.Equal("Vila Madalena", Value(xml, "xBairro"));
        Assert.Equal("05435000", Value(xml, "CEP"));
        Assert.True(Has(xml, "IBSCBS"));
        Assert.Equal("000001", Value(xml, "cClassTrib"));
    }

    [Fact]
    public void FairDps_StatesTheWithheldRateAndTheFairsCity()
    {
        var data = Company();
        var invoice = Invoice(data, "200", Agromaquinas, IssueDay, 9_500m, fair: true);
        var facts = BrazilModule.Facts(data, invoice, null, "200", Now);
        var xml = NfseXml.Dps(data, facts).ToString();

        Assert.Empty(SchemaErrors(xml, "DPS_v1.02.xsd"));
        Assert.Equal(286.90m, facts.Facts.IssAmount);
        Assert.Equal("2", Value(xml, "tpRetISSQN"));
        Assert.Equal("3.02", Value(xml, "pAliq"));
        Assert.Equal(BrazilCities.Campinas, Value(xml, "cLocPrestacao"));
        Assert.Equal("8734210", XmlNames(xml, "IM")[1]);
    }

    [Fact]
    public void BeforeTheReform_TheDpsHasNoIbsCbsGroup()
    {
        var data = Company();
        var invoice = Invoice(data, "181", Padaria, new DateTime(2027, 1, 20), 4_800m);
        var xml = NfseXml.Dps(data, BrazilModule.Facts(data, invoice, null, "181", new DateTimeOffset(2027, 1, 20, 12, 0, 0, TimeSpan.Zero))).ToString();

        Assert.Empty(SchemaErrors(xml, "DPS_v1.02.xsd"));
        Assert.False(Has(xml, "IBSCBS"));
    }

    /// <summary>An issued invoice and a substitute for it whose lines are <paramref name="after"/>.</summary>
    private static (Core.Models.Transactions.Invoice Invoice, CorrectionNote Note, string Key) Replacing(Core.Data.CompanyData data, params Core.Models.Common.LineItem[] after)
    {
        var invoice = Invoice(data, "199", Padaria, IssueDay, 2_600m);
        var key = NfseKeys.AccessKey(BrazilCities.SaoPaulo, Cnpj, 23, IssueDay, "00001", "199");
        invoice.EInvoice = new EInvoiceRecord { Country = Core.EInvoicing.EInvoiceCountry.Brazil, Status = EInvoiceStatus.Accepted, Ids = new EInvoiceIdentifiers { NfseKey = key } };
        var note = new CorrectionNote
        {
            Id = "206", Number = "206", InvoiceId = invoice.Id, CustomerId = Padaria, Correction = CorrectionKind.FixDetails, NfseMotive = NfseMotives.Other,
            ReasonText = "Descrição trocada: o vídeo é de 60 segundos, não de 30.", After = [.. after]
        };
        (data.CorrectionNotes ??= []).Add(note);
        return (invoice, note, key);
    }

    [Fact]
    public void SubstituteDps_NamesTheNoteItReplaces_WithTheCorrectedDescription()
    {
        var data = Company();
        var (invoice, note, key) = Replacing(data, new Core.Models.Common.LineItem { Description = "Vídeo institucional de 60 segundos", Quantity = 1, UnitPrice = 2_600m });
        var facts = BrazilModule.Facts(data, invoice, note, "206", Now);
        var xml = NfseXml.Dps(data, facts).ToString();

        Assert.Empty(SchemaErrors(xml, "DPS_v1.02.xsd"));
        Assert.Equal(key, Value(xml, "chSubstda"));
        Assert.Equal("99", Value(xml, "cMotivo"));
        Assert.Equal("2600.00", Value(xml, "vServ"));
        Assert.Equal("Vídeo institucional de 60 segundos", Value(xml, "xDescServ"));
        Assert.Equal("206", Value(xml, "nDPS"));
    }

    [Theory]
    [InlineData(1_300, "Descrição trocada: o vídeo é de 60 segundos, não de 30.", "ARGO-BR-LOCKED")]
    [InlineData(2_600, "Vídeo errado", "ARGO-BR-REASON")]
    public void ASubstituteThatChangesTheValue_OrGivesAShortReason_IsStopped(int value, string reason, string code)
    {
        var data = Company();
        var (_, note, _) = Replacing(data, new Core.Models.Common.LineItem { Description = "Vídeo institucional", Quantity = 1, UnitPrice = value });
        note.ReasonText = reason;
        note.NfseMotive = "05";

        var problems = new BrazilModule().Check(data, new EInvoiceDocument { Number = "206", TypeCode = EInvoiceTypeCodes.Corrected, IssueDate = DateOnly.FromDateTime(IssueDay) });

        Assert.Contains(problems, p => p.Code == code);
    }

    [Fact]
    public void CancellationRequest_FollowsTheSchema_AndIsSigned()
    {
        var data = Company();
        var key = NfseKeys.AccessKey(BrazilCities.SaoPaulo, Cnpj, 26, IssueDay, "00001", "202");
        var request = NfseXml.Cancellation(data, key, "2", "Ensaio adiado pela cliente; a nova data ainda não foi marcada.", Now);
        using var certificate = NfseSigning.Load(Certificate(), Password)!;
        var signed = NfseSigning.Sign(request, certificate);

        Assert.Empty(SchemaErrors(signed, "pedRegEvento_v1.02.xsd"));
        Assert.Equal("PRE" + key + "101101", XmlId(signed));
        Assert.Equal("Cancelamento de NFS-e", Value(signed, "xDesc"));
        Assert.True(NfseSigning.Verify(signed));
    }

    [Fact]
    public void SignedDps_FollowsTheSchema_AndAChangedValueBreaksTheSignature()
    {
        var data = Company();
        var invoice = Invoice(data, "198", Padaria, IssueDay, 4_800m);
        using var certificate = NfseSigning.Load(Certificate(), Password)!;
        var signed = NfseSigning.Sign(NfseXml.Dps(data, BrazilModule.Facts(data, invoice, null, "198", Now)), certificate);

        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?><DPS", signed);
        Assert.Empty(SchemaErrors(signed, "DPS_v1.02.xsd"));
        Assert.Contains("#" + XmlId(signed), signed);
        Assert.Contains(NfseSigning.SignatureMethod, signed);
        Assert.True(NfseSigning.Verify(signed));
        Assert.False(NfseSigning.Verify(signed.Replace("<vServ>4800.00</vServ>", "<vServ>480.00</vServ>")));
    }

    [Fact]
    public void AccessKeys_AreFiftyCharactersWithAModulo11CheckDigit()
    {
        var key = NfseKeys.AccessKey(BrazilCities.SaoPaulo, Cnpj, 22, IssueDay, "00001", "198");

        Assert.Equal(50, key.Length);
        Assert.StartsWith("355030822" + Cnpj + "0000000000022" + "2704" + "00001", key);
        Assert.Equal(NfseKeys.CheckDigit(key[..49]).ToString(), key[49..]);
        Assert.Equal(key, NfseXml.ReadNfse($"<NFSe xmlns=\"{NfseXml.Ns}\"><infNFSe Id=\"NFS{key}\"><nNFSe>22</nNFSe></infNFSe></NFSe>")!.Key);
    }

    [Theory]
    [InlineData("Rua dos Pinheiros, 870, conj. 42 - Pinheiros", "Rua dos Pinheiros", "870", "conj. 42", "Pinheiros")]
    [InlineData("Av. Paulista, 1842 - Bela Vista", "Av. Paulista", "1842", null, "Bela Vista")]
    [InlineData("Estrada do Campo Limpo - Jardim Ingá", "Estrada do Campo Limpo", "S/N", null, "Jardim Ingá")]
    public void StreetLines_SplitIntoTheDpsAddressParts(string line, string street, string number, string? complement, string district)
    {
        var parts = NfseXml.SplitStreet(line)!;

        Assert.Equal(new BrazilStreet(street, number, complement, district), parts);
    }

    [Theory]
    [InlineData("34.812.576/0001-75", true)]
    [InlineData("45.209.318/0001-15", true)]
    [InlineData("34.812.576/0001-76", false)]
    [InlineData("11.111.111/1111-11", false)]
    [InlineData("12.ABC.345/01DE-35", true)]
    [InlineData("12.abc.345/01de-35", true)]
    [InlineData("12.ABC.345/01DE-36", false)]
    [InlineData("12.ABC.345/01DE-3A", false)]
    public void CnpjCheckDigits(string cnpj, bool valid) => Assert.Equal(valid, BrazilModule.IsValidCnpj(cnpj));

    [Fact]
    public void AnAlphanumericCnpj_KeepsItsLetters_InTheDpsTheCancellationAndTheDominioFile()
    {
        var data = Company();
        data.Settings.Company.SalesTaxRegistrations[0].Number = "12.abc.345/01de-35";
        data.GetCustomer(Padaria)!.TaxNumber = "7K.2QX.8P4/0001-20";
        var invoice = Invoice(data, "198", Padaria, IssueDay, 4_800m);
        var xml = NfseXml.Dps(data, BrazilModule.Facts(data, invoice, null, "198", Now)).ToString();
        var key = NfseKeys.AccessKey(BrazilCities.SaoPaulo, BrazilCompany.Cnpj(data)!, 26, IssueDay, "00001", "202");
        using var certificate = NfseSigning.Load(Certificate(), Password)!;
        var cancellation = NfseSigning.Sign(NfseXml.Cancellation(data, key, "2", "Ensaio adiado pela cliente; a nova data ainda não foi marcada.", Now), certificate);
        invoice.EInvoice = new EInvoiceRecord { Country = Core.EInvoicing.EInvoiceCountry.Brazil, Status = EInvoiceStatus.Accepted };

        Assert.Empty(SchemaErrors(xml, "DPS_v1.02.xsd"));
        Assert.Equal("DPS3550308212ABC34501DE3500001000000000000198", XmlId(xml));
        Assert.Equal(["12ABC34501DE35", "7K2QX8P4000120"], XmlNames(xml, "CNPJ"));
        Assert.True(BrazilCompany.IsCompany(data.GetCustomer(Padaria)));
        Assert.Empty(SchemaErrors(cancellation, "pedRegEvento_v1.02.xsd"));
        Assert.Equal("12ABC34501DE35", Value(cancellation, "CNPJAutor"));
        Assert.StartsWith("|0000|12ABC34501DE35|", DominioExport.Build(data, new DateTime(2027, 4, 1), new DateTime(2027, 4, 30), new DominioCodes { Entries = false }).Text);
    }

    [Theory]
    [InlineData("00001", true)]
    [InlineData("49999", true)]
    [InlineData("50000", false)]
    [InlineData("1", false)]
    public void DpsSeries_IsForTheBusinesssOwnSoftware(string series, bool valid) => Assert.Equal(valid, BrazilModule.IsValidSeries(series));

    [Fact]
    public void TheOfficialListsAreComplete()
    {
        Assert.Equal(5_571, BrazilCities.All.Count);
        Assert.Equal("Campinas", BrazilCities.Find(BrazilCities.Campinas)!.Name);
        Assert.Equal(338, BrazilServices.All.Count);
        Assert.Equal(IssPlace.Event, BrazilServices.Find(BrazilServices.Fairs)!.IssPlace);
        Assert.True(BrazilServices.Find(BrazilServices.Fairs)!.CompanyCustomerWithholds);
        Assert.Equal(IssPlace.Provider, BrazilServices.Find(BrazilServices.Advertising)!.IssPlace);
        Assert.False(BrazilServices.Find(BrazilServices.Advertising)!.CompanyCustomerWithholds);
        Assert.Equal(IssPlace.Event, BrazilServices.Find("070201")!.IssPlace);
        Assert.Equal("Serviços de campanhas publicitárias", BrazilNbs.Find("114061100")!.Description);
        Assert.Contains("competência", NfseMessages.OfficialText("E0015"));
    }

    private static string XmlId(string xml) => System.Xml.Linq.XDocument.Parse(xml).Root!.Elements().First().Attribute("Id")!.Value;

    private static List<string> XmlNames(string xml, string name) =>
        System.Xml.Linq.XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == name).Select(e => e.Value).ToList();
}
