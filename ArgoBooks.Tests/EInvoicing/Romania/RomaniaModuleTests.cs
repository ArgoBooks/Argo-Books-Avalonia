using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Romanian;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Romania.RomaniaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Romania;

/// <summary>Romania's CIUS-RO file: the codes and places CIUS-RO and ANAF's code guide ask for, Romania's own checks, and its corrective documents.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class RomaniaModuleTests : IDisposable
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private readonly EInvoicingScope _scope = new();

    public RomaniaModuleTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Romania, true);
        EInvoiceModules.Override(EInvoiceCountry.Romania, new RomaniaModule(new FakeCertificates(Certificate()), (_, context) => context.Http));
    }

    public void Dispose()
    {
        EInvoiceModules.Override(EInvoiceCountry.Romania, null);
        _scope.Dispose();
    }

    private static XElement Root(byte[] file) => XDocument.Load(new MemoryStream(file)).Root!;

    private static XElement Party(XElement root, string role) => root.Element(Cac + role)!.Element(Cac + "Party")!;

    private static string? TaxId(XElement party, string scheme) =>
        party.Elements(Cac + "PartyTaxScheme").FirstOrDefault(t => t.Element(Cac + "TaxScheme")!.Element(Cbc + "ID")!.Value == scheme)?.Element(Cbc + "CompanyID")!.Value;

    private static Invoice Issued(Core.Data.CompanyData data, string taxCode = "RO:standard")
    {
        var invoice = Invoice(data, taxCode: taxCode);
        EInvoicingKit.Issue(data, invoice);
        return invoice;
    }

    [Fact]
    public void AnInvoice_IsWrittenAsCiusRo_WithCountyCodesAndTheSector()
    {
        var data = Company();
        var invoice = Issued(data);

        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceFormat.UblCiusRo, EInvoiceRouteKind.FileExport), (record.Format, record.Route));
        var root = Root(record.File!);
        Assert.Equal(EInvoiceProfiles.CiusRoId, root.Element(Cbc + "CustomizationID")!.Value);
        Assert.Equal("380", root.Element(Cbc + "InvoiceTypeCode")!.Value);

        var seller = Party(root, "AccountingSupplierParty");
        Assert.Equal("RO-CJ", seller.Descendants(Cbc + "CountrySubentity").Single().Value);
        Assert.Equal("RO" + Cui, TaxId(seller, "VAT"));

        var buyer = Party(root, "AccountingCustomerParty");
        Assert.Equal("RO-B", buyer.Descendants(Cbc + "CountrySubentity").Single().Value);
        Assert.Equal("SECTOR3", buyer.Descendants(Cbc + "CityName").Single().Value);
        Assert.Equal("RO87654321", TaxId(buyer, "VAT"));
        Assert.Equal("87654321", buyer.Element(Cac + "PartyLegalEntity")!.Element(Cbc + "CompanyID")!.Value);
        Assert.Equal(record.File!.Length, EInvoiceModules.For(EInvoiceCountry.Romania)!.Write(data, EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.Romania, invoice, null), record).Content.Length);
    }

    [Fact]
    public void AnInvoice_WaitsForAnafsValidator_WithFiveWorkingDaysToReachSpv()
    {
        var data = Company();
        var invoice = Issued(data);

        var record = invoice.EInvoice!;
        Assert.Equal(EInvoiceStatus.WaitingToSend, record.Status);
        Assert.Equal(EInvoiceResults.WaitingForCheck, record.History.Last().Text);
        Assert.Equal(new DateTime(2027, 3, 17).AddDays(1).AddTicks(-1), record.Deadline);
        Assert.Equal(EInvoiceOutboxAction.Send, Assert.Single(data.EInvoiceOutbox!).Action);
    }

    [Fact]
    public void AConsumerWhoGivesNoCode_IsWrittenAsThirteenZeros()
    {
        var data = Company();
        MakeConsumer(data);
        var invoice = Issued(data);

        var buyer = Party(Root(invoice.EInvoice!.File!), "AccountingCustomerParty");
        Assert.Equal(RomanianCodes.NoCode, buyer.Element(Cac + "PartyLegalEntity")!.Element(Cbc + "CompanyID")!.Value);
        Assert.Null(TaxId(buyer, "VAT"));
        Assert.Equal("RO-IS", buyer.Descendants(Cbc + "CountrySubentity").Single().Value);
        var document = EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.Romania, invoice, null);
        Assert.True(document.Country.Romania!.ConsumerWithoutCode);
    }

    [Fact]
    public void AConsumerWhoGivesTheirCnp_IsIdentifiedByIt()
    {
        var data = Company();
        MakeConsumer(data, "1960229410018");
        var invoice = Issued(data);

        var buyer = Party(Root(invoice.EInvoice!.File!), "AccountingCustomerParty");
        Assert.Equal("1960229410018", buyer.Element(Cac + "PartyLegalEntity")!.Element(Cbc + "CompanyID")!.Value);
        Assert.False(EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.Romania, invoice, null).Country.Romania!.ConsumerWithoutCode);
    }

    [Fact]
    public void ACustomerWithoutTheRoPrefix_IsNotAVatPayer_SoItsCuiIsItsLegalIdentifierOnly()
    {
        var data = Company();
        data.Customers.Single().TaxNumber = "87654321";
        var invoice = Issued(data);

        var buyer = Party(Root(invoice.EInvoice!.File!), "AccountingCustomerParty");
        Assert.Null(TaxId(buyer, "VAT"));
        Assert.Equal("87654321", buyer.Element(Cac + "PartyLegalEntity")!.Element(Cbc + "CompanyID")!.Value);
    }

    [Fact]
    public void ASmallEnterprise_ShowsItsCuiAsATaxRegistration_AndNoVatNumbers()
    {
        var data = Company();
        data.Settings.Company.SalesTaxRegistrations.Single().Number = Cui;
        var invoice = Issued(data, "RO:small-business");

        var root = Root(invoice.EInvoice!.File!);
        var seller = Party(root, "AccountingSupplierParty");
        Assert.Null(TaxId(seller, "VAT"));
        Assert.Equal(Cui, TaxId(seller, "FC"));
        var buyer = Party(root, "AccountingCustomerParty");
        Assert.Null(TaxId(buyer, "VAT"));
        Assert.Equal("87654321", buyer.Element(Cac + "PartyLegalEntity")!.Element(Cbc + "CompanyID")!.Value);
        Assert.All(root.Descendants(Cac + "ClassifiedTaxCategory"), c => Assert.Equal("O", c.Element(Cbc + "ID")!.Value));
    }

    [Fact]
    public void ABucharestAddressWithoutItsSector_IsStoppedByBrRo100()
    {
        var data = Company();
        data.Customers.Single().Address.City = "București";
        var invoice = Invoice(data);

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.True(issue.Stopped);
        Assert.Contains(issue.Problems, p => p.Code == "BR-RO-100");
    }

    [Fact]
    public void ARomanianBusinessCustomerWhoseTaxNumberIsNoCui_IsStopped()
    {
        var data = Company();
        data.Customers.Single().TaxNumber = "J40/123/2020";
        var issue = EInvoiceIssuer.Begin(data, Invoice(data))!;

        Assert.True(issue.Stopped);
        var problem = Assert.Single(issue.Problems, p => p.Code == "RO-BUYER-CUI");
        Assert.Equal((EInvoiceFieldTarget.Customer, "TaxNumber"), (problem.Field!.Target, problem.Field.Name));
    }

    [Fact]
    public void ACreditNoteWithALineThatAdds_BreaksAnafsCodeGuide()
    {
        var document = new EInvoiceDocument
        {
            Number = "CN-1",
            TypeCode = EInvoiceTypeCodes.CreditNote,
            Lines = [new EInvoiceLine { Id = "1", Name = "Retur", Quantity = -1, NetPrice = 100m, NetAmount = -100m }]
        };

        var problems = RomaniaChecks.Run(Company(), document);

        Assert.Equal("RO-381-POSITIVE", Assert.Single(problems).Code);
    }

    [Fact]
    public void CreditingPart_IsA381WithPositiveLinesCitingTheOriginal()
    {
        var data = Company();
        var invoice = Issued(data);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(1));
        note.After![0].Quantity = 1;

        EInvoiceCorrections.Issue(data, invoice, note);

        var root = Root(note.EInvoice!.File!);
        Assert.Equal("CreditNote", root.Name.LocalName);
        Assert.Equal("381", root.Element(Cbc + "CreditNoteTypeCode")!.Value);
        var line = Assert.Single(root.Elements(Cac + "CreditNoteLine"));
        Assert.Equal("1", line.Element(Cbc + "CreditedQuantity")!.Value);
        Assert.Equal("500.00", line.Element(Cbc + "LineExtensionAmount")!.Value);
        Assert.Equal(invoice.InvoiceNumber, root.Descendants(Cac + "InvoiceDocumentReference").Single().Element(Cbc + "ID")!.Value);
        Assert.Equal(EInvoiceStatus.WaitingToSend, note.EInvoice.Status);
    }

    [Fact]
    public void ChargingMore_IsANewInvoiceForWhatIsAddedOnly()
    {
        var data = Company();
        var invoice = Issued(data);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.ChargeMore, IssueDay.AddDays(1));
        note.After![0].Quantity = 3;

        EInvoiceCorrections.Issue(data, invoice, note);

        var root = Root(note.EInvoice!.File!);
        Assert.Equal("Invoice", root.Name.LocalName);
        Assert.Equal("380", root.Element(Cbc + "InvoiceTypeCode")!.Value);
        Assert.Empty(root.Elements(Cac + "BillingReference"));
        var line = Assert.Single(root.Elements(Cac + "InvoiceLine"));
        Assert.Equal("1", line.Element(Cbc + "InvoicedQuantity")!.Value);
        Assert.Equal("605.00", root.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
    }

    [Fact]
    public void FixingDetails_CreditsTheWholeInvoiceWithA381()
    {
        var data = Company();
        var invoice = Issued(data);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.FixDetails, IssueDay.AddDays(1));

        var issued = EInvoiceCorrections.Issue(data, invoice, note);

        var root = Root(note.EInvoice!.File!);
        Assert.Equal("381", root.Element(Cbc + "CreditNoteTypeCode")!.Value);
        Assert.Equal("1573.00", root.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
        Assert.All(root.Elements(Cac + "CreditNoteLine"), l => Assert.DoesNotContain("-", l.Element(Cbc + "LineExtensionAmount")!.Value));
        Assert.NotNull(issued.Replacement);
    }

    [Theory]
    [InlineData("Cluj", "RO-CJ")]
    [InlineData("CJ", "RO-CJ")]
    [InlineData("ro-cj", "RO-CJ")]
    [InlineData("Constanța", "RO-CT")]
    [InlineData("Constanta", "RO-CT")]
    [InlineData("Bistrita-Nasaud", "RO-BN")]
    [InlineData("Bucuresti", "RO-B")]
    [InlineData("Bucharest", "RO-B")]
    [InlineData("Ontario", null)]
    public void Counties_AreReadByCodeOrNameWithOrWithoutDiacritics(string text, string? code) =>
        Assert.Equal(code, RomanianCodes.County(text));

    [Theory]
    [InlineData("Sector 3", "SECTOR3")]
    [InlineData("Sectorul 4", "SECTOR4")]
    [InlineData("București, sector 2", "SECTOR2")]
    [InlineData("Sect. 6", "SECTOR6")]
    [InlineData("Sector 7", null)]
    [InlineData("Sibiu", null)]
    public void BucharestSectors_AreWrittenTheWayCiusRoAsks(string city, string? sector) =>
        Assert.Equal(sector, RomanianCodes.Sector(city));

    [Theory]
    [InlineData("RO 123 456 78", "12345678", true)]
    [InlineData("ro12345678", "12345678", true)]
    [InlineData("12345678", "12345678", false)]
    [InlineData("1", null, false)]
    [InlineData("12345678901", null, false)]
    [InlineData("J40/123/2020", null, false)]
    public void Cuis_KeepWhetherTheyCameWithTheVatPrefix(string text, string? digits, bool vat)
    {
        var cui = RomanianCui.Parse(text);
        Assert.Equal(digits, cui?.Digits);
        if (cui != null)
            Assert.Equal(vat, cui.VatPayer);
    }

    [Theory]
    [InlineData("1960229410018", "1960229410018")]
    [InlineData("196 0229 410018", "1960229410018")]
    [InlineData("RO1960229410018", null)]
    [InlineData("12345", null)]
    public void Cnps_AreThirteenDigits(string text, string? cnp) => Assert.Equal(cnp, RomanianCodes.Cnp(text));

    [Fact]
    public void AnafsValidatorMessages_GetThePlainMeaningOfTheirRule()
    {
        var problem = AnafMessages.Problem("E: validari globale  eroare: [BR-RO-010] Numarul facturii (BT-1) trebuie sa contina cel putin un caracter numeric");

        Assert.Equal(("BR-RO-010", EInvoiceProblemSource.TaxSystem), (problem.Code, problem.Source));
        Assert.Equal(EInvoiceRuleMeanings.For("BR-RO-010").Meaning, problem.Meaning);
        Assert.StartsWith("E: validari globale", problem.SystemText);
        Assert.Equal(EInvoiceFieldTarget.Invoice, problem.Field!.Target);
    }

    [Theory]
    [InlineData("Nu aveti drept in SPV pentru CIF=12345678", "ANAF-RIGHTS", true)]
    [InlineData("CIF introdus= 123a nu este un numar", "ANAF-CUI", true)]
    [InlineData("Marime fisier transmis mai mare de 10 MB.", "ANAF-SIZE", false)]
    [InlineData("E: schema eroare: cvc-complex-type.2.4.a: Invalid content was found starting with element 'cbc:Note'.", "ANAF-SCHEMA", false)]
    [InlineData("Ceva nou", "ANAF", false)]
    public void AnafsOtherMessages_SayWhatToDo(string message, string code, bool access)
    {
        var problem = AnafMessages.Problem(message);

        Assert.Equal(code, problem.Code);
        Assert.NotEmpty(problem.Meaning);
        Assert.NotEmpty(problem.WhatToDo);
        Assert.Equal(access, AnafMessages.IsAccess(message));
    }
}
