using System.Text;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Slovak;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Slovakia.SlovakiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Slovakia;

public sealed class SlovakiaModuleTests
{
    private readonly SlovakiaModule _module = new();

    [Fact]
    public void TheInvoiceUuid_MatchesTheSolutionArchitecturesExample()
    {
        var uuid = SlovakIds.InvoiceUuid("0088", "5060012349998", "380", "33445566", new DateOnly(2026, 1, 13));

        Assert.Equal("1780de4f-a87c-50cc-9d8a-f982abe36912", uuid.ToString());
    }

    [Theory]
    [InlineData("2023456787", "2023456787", null)]
    [InlineData("SK2023456787", "2023456787", "SK2023456787")]
    [InlineData("sk 2023 456 787", "2023456787", "SK2023456787")]
    [InlineData("202345678", null, null)]
    [InlineData("CZ2023456787", null, null)]
    public void DicAndIcDph_AreReadFromEitherForm(string text, string? dic, string? icDph)
    {
        Assert.Equal(dic, SlovakIds.Dic(text));
        Assert.Equal(icDph, SlovakIds.IcDph(text));
    }

    [Fact]
    public void Prepare_AddressesBothPartiesByTheirDic_AndGivesTheUuid()
    {
        var document = Document();

        _module.Prepare(Company(), document);

        Assert.Equal(("0245", SellerDic), (document.Seller.ElectronicAddress!.Scheme, document.Seller.ElectronicAddress.Value));
        Assert.Equal(("0245", BuyerDic), (document.Buyer.ElectronicAddress!.Scheme, document.Buyer.ElectronicAddress.Value));
        Assert.Equal("FA/2027/0001", document.BuyerReference);
        var expected = SlovakIds.InvoiceUuid("0245", SellerDic, "380", "FA/2027/0001", new DateOnly(2027, 3, 10)).ToString();
        Assert.Equal(expected, document.Country.Slovakia!.Uuid);
    }

    [Fact]
    public void TheBuyersOwnDic_WinsOverTheIcDph_AndAnotherRealScheme_IsKept()
    {
        var withDic = Document();
        withDic.Buyer.TaxRegistrationId = "2099999803";
        _module.Prepare(Company(), withDic);
        var withGln = Document();
        withGln.Buyer.ElectronicAddress = new EInvoiceId("9508397101047", "0088");
        _module.Prepare(Company(), withGln);

        Assert.Equal("2099999803", withDic.Buyer.ElectronicAddress!.Value);
        Assert.Equal(("0088", "9508397101047"), (withGln.Buyer.ElectronicAddress!.Scheme, withGln.Buyer.ElectronicAddress.Value));
    }

    [Fact]
    public void NotesAndTheCorrectionReason_BecomeTheOneNotePeppolAllows()
    {
        var document = Document();
        document.Notes = [new EInvoiceNote { Text = "Ďakujeme za objednávku." }, new EInvoiceNote { Text = " " }, new EInvoiceNote { Text = "Tovar zostáva naším majetkom." }];
        document.CorrectionReason = "Zľava za oneskorenie";

        _module.Prepare(Company(), document);

        var note = Assert.Single(document.Notes);
        Assert.Equal("Zľava za oneskorenie\nĎakujeme za objednávku.\nTovar zostáva naším majetkom.", note.Text);
        Assert.Null(document.CorrectionReason);
        Assert.DoesNotContain(EInvoiceChecks.Run(document, EInvoiceProfile.PeppolBis), p => p.Code == "PEPPOL-EN16931-R002");
    }

    [Fact]
    public void ACorrectionReasonBesideANote_BreaksR002_WhenNothingFoldsThem()
    {
        var document = Document();
        document.Notes = [new EInvoiceNote { Text = "Ďakujeme." }];
        document.CorrectionReason = "Oprava ceny";

        Assert.Contains(EInvoiceChecks.Run(document, EInvoiceProfile.PeppolBis), p => p.Code == "PEPPOL-EN16931-R002");
    }

    [Theory]
    [InlineData("SK", false, "S", EInvoiceFormat.UblPeppol)]
    [InlineData("SK", true, "S", EInvoiceFormat.PdfOnly)]
    [InlineData("CZ", false, "S", EInvoiceFormat.PdfOnly)]
    [InlineData("SK", false, "E", EInvoiceFormat.PdfOnly)]
    [InlineData("SK", false, "AE", EInvoiceFormat.UblPeppol)]
    public void OnlyDomesticSuppliesToBusinesses_NeedAnEInvoice(string buyerCountry, bool consumer, string category, EInvoiceFormat expected)
    {
        var document = Document(buyerCountry, consumer);
        document.VatBreakdown[0].Category = category;

        Assert.Equal(expected, _module.FormatFor(Company(), document));
    }

    [Fact]
    public void TheBuyersCountry_ComesFromTheVatNumberFirst()
    {
        var document = Document();
        document.Buyer.Address.CountryCode = "AT";

        Assert.Equal("SK", SlovakiaModule.BuyerCountry(document));
    }

    [Fact]
    public void MissingSlovakIdentifiers_AreCaughtBeforeSending()
    {
        var data = Company(key: null);
        var document = Document();
        document.Seller.VatId = null;
        document.Seller.TaxRegistrationId = null;
        document.Buyer.VatId = null;
        document.Buyer.Address.CountryCode = "SK";
        _module.Prepare(data, document);

        var codes = _module.Check(data, document).Select(p => p.Code).ToList();

        Assert.Equal(["ARGO-SK-IC-DPH", "ARGO-SK-DIC", "ARGO-SK-BUYER-DIC", "ARGO-SK-API-KEY"], codes);
    }

    [Fact]
    public void ACreditNote_MustNameTheInvoiceItCorrects()
    {
        var document = Document();
        document.TypeCode = EInvoiceTypeCodes.CreditNote;
        _module.Prepare(Company(), document);
        var unnamed = _module.Check(Company(), document).Select(p => p.Code).ToList();
        document.PrecedingInvoices.Add(new EInvoicePrecedingInvoice { Number = "FA/2027/0001", IssueDate = new DateOnly(2027, 3, 1) });

        Assert.Equal(["ARGO-SK-ORIGINAL"], unnamed);
        Assert.Empty(_module.Check(Company(), document));
    }

    [Fact]
    public void TheFile_IsPeppolBisUbl_AndPassesThePeppolChecks()
    {
        var data = Company();
        var document = Document();
        document.Notes = [new EInvoiceNote { Text = "Prvá poznámka" }, new EInvoiceNote { Text = "Druhá poznámka" }];
        _module.Prepare(data, document);
        var record = Record();

        var file = _module.Write(data, document, record);
        var xml = Encoding.UTF8.GetString(file.Content);
        var parsed = System.Xml.Linq.XDocument.Parse(xml);

        Assert.Empty(EInvoiceChecks.Run(document, EInvoiceProfile.PeppolBis));
        Assert.Equal(EInvoiceFormat.UblPeppol, file.Format);
        Assert.Equal("FA_2027_0001.xml", file.FileName);
        Assert.Equal("urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0", Value(xml, "CustomizationID"));
        Assert.Equal("urn:fdc:peppol.eu:2017:poacc:billing:01:1.0", Value(xml, "ProfileID"));
        var endpoints = parsed.Descendants().Where(e => e.Name.LocalName == "EndpointID").Select(e => (e.Attribute("schemeID")?.Value, e.Value)).ToList();
        Assert.Equal([("0245", SellerDic), ("0245", BuyerDic)], endpoints);
        Assert.Single(parsed.Root!.Elements(), e => e.Name.LocalName == "Note");
        Assert.Contains("SK" + BuyerDic, xml);
        Assert.Equal(document.Country.Slovakia!.Uuid, record.Ids.Uuid);
    }

    [Fact]
    public void A384BetweenSlovakParties_PassesP0112_ByTheirVatNumbers()
    {
        var document = Document();
        document.TypeCode = EInvoiceTypeCodes.Corrected;
        document.Buyer.Address.CountryCode = "AT";
        var slovak = EInvoiceChecks.Run(document, EInvoiceProfile.PeppolBis);
        document.Buyer.VatId = "ATU12345678";
        var mixed = EInvoiceChecks.Run(document, EInvoiceProfile.PeppolBis);

        Assert.DoesNotContain(slovak, p => p.Code == "PEPPOL-EN16931-P0112");
        Assert.Contains(mixed, p => p.Code == "PEPPOL-EN16931-P0112");
    }

    [Fact]
    public void TheModule_IsRegisteredForSlovakia_AndSendsThroughB2Brouter()
    {
        var module = EInvoiceModules.For(EInvoiceCountry.Slovakia);
        var data = Company();

        Assert.IsType<SlovakiaModule>(module);
        Assert.IsType<B2BrouterRoute>(module!.CreateRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Slovakia)));
        data.Settings.EInvoicing!.Slovakia!.Route = Core.EInvoicing.Settings.EInvoiceRouteChoice.FileExport;
        Assert.Null(module.CreateRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Slovakia)));
        Assert.False(EInvoicingRelease.IsOn(EInvoiceCountry.Slovakia));
    }
}

[Collection(Services.EInvoicing.EInvoicingStaticsCollection.Name)]
public sealed class SlovakiaIssueTests : IDisposable
{
    private readonly Services.EInvoicing.EInvoicingScope _scope = new();

    public SlovakiaIssueTests() => EInvoicingRelease.Set(EInvoiceCountry.Slovakia, true);

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void AnInvoiceToASlovakBusiness_IsIssuedAsPeppolUbl_AndWaitsToSend()
    {
        var data = Company();
        var invoice = Invoice(data, notes: "Ďakujeme za objednávku.");

        Issue(data, invoice);

        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.WaitingToSend, EInvoiceFormat.UblPeppol, EInvoiceRouteKind.Provider, EInvoiceEnvironment.Test),
            (record.Status, record.Format, record.Route, record.Environment));
        var xml = Encoding.UTF8.GetString(record.File!);
        Assert.Equal(SellerDic, Value(xml, "EndpointID"));
        Assert.Equal("Ďakujeme za objednávku.", Value(xml, "Note"));
        Assert.Matches("^[0-9a-f]{8}-[0-9a-f]{4}-5[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", record.Ids.Uuid);
        Assert.Single(data.EInvoiceOutbox!);
    }

    [Fact]
    public void AnInvoiceToAPrivatePerson_NeedsNoEInvoice()
    {
        var data = Company();
        var customer = data.Customers.Single();
        customer.CompanyName = null;
        customer.TaxNumber = null;
        var invoice = Invoice(data);

        Issue(data, invoice);

        Assert.Equal(EInvoiceStatus.NotNeeded, invoice.EInvoice!.Status);
    }

    [Fact]
    public void ACreditNote_GoesAs381_NamingTheInvoiceItCorrects()
    {
        var data = Company();
        var invoice = Accepted(data);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(5));
        note.After![0].Quantity = 0;
        note.ReasonText = "Konzultácie sa nekonali";
        var issued = EInvoiceCorrections.Issue(data, invoice, note);

        Assert.False(issued.Issue.Stopped, string.Join(", ", issued.Issue.Problems.Select(p => p.Code)));
        var xml = Encoding.UTF8.GetString(note.EInvoice!.File!);
        Assert.Equal("381", Value(xml, "CreditNoteTypeCode"));
        Assert.Equal(invoice.InvoiceNumber, OriginalNumber(xml));
        Assert.Equal("#ACD#Konzultácie sa nekonali", Value(xml, "Note"));
    }

    [Fact]
    public void FixingDetails_GoesAs384_BetweenTwoSlovakParties()
    {
        var data = Company();
        var invoice = Accepted(data);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.FixDetails, IssueDay.AddDays(5));
        note.ReasonText = "Nesprávna adresa odberateľa";
        var issued = EInvoiceCorrections.Issue(data, invoice, note);

        Assert.False(issued.Issue.Stopped, string.Join(", ", issued.Issue.Problems.Select(p => p.Code)));
        var xml = Encoding.UTF8.GetString(note.EInvoice!.File!);
        Assert.Equal("384", Value(xml, "InvoiceTypeCode"));
        Assert.Equal(invoice.InvoiceNumber, OriginalNumber(xml));
    }

    private static string? Value(string xml, string localName) => SlovakiaTestKit.Value(xml, localName);

    private static string OriginalNumber(string xml) => System.Xml.Linq.XDocument.Parse(xml).Descendants().First(e => e.Name.LocalName == "InvoiceDocumentReference")
        .Elements().First(e => e.Name.LocalName == "ID").Value;

    private static void Issue(Core.Data.CompanyData data, Core.Models.Transactions.Invoice invoice)
    {
        var issue = Core.EInvoicing.Issuing.EInvoiceIssuer.Begin(data, invoice)!;
        Assert.False(issue.Stopped, string.Join(", ", issue.Problems.Select(p => p.Code)));
        invoice.Status = Core.Enums.InvoiceStatus.Sent;
        data.Invoices.Add(invoice);
        issue.Complete();
    }

    private static Core.Models.Transactions.Invoice Accepted(Core.Data.CompanyData data)
    {
        var invoice = Invoice(data);
        Issue(data, invoice);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        invoice.EInvoice.Ids.B2BrouterId = FakeB2Brouter.InvoiceId;
        data.EInvoiceOutbox!.Clear();
        return invoice;
    }
}
