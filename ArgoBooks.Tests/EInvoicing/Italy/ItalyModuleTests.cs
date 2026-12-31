using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Italian;

public class ItalyModuleTests
{
    private static XElement Root(byte[] xml) => XDocument.Load(new MemoryStream(xml)).Root!;

    private static XElement General(byte[] xml) =>
        Root(xml).Element("FatturaElettronicaBody")!.Element("DatiGenerali")!.Element("DatiGeneraliDocumento")!;

    [Theory]
    [InlineData(1, "00001")]
    [InlineData(35, "0000Z")]
    [InlineData(36, "00010")]
    [InlineData(99_999, "0255R")]
    public void Progressive_CountsInBase36(int value, string expected)
    {
        Assert.Equal(expected, ItalyFiles.Progressive(value));
    }

    [Theory]
    [InlineData("01234567897", true)]
    [InlineData("12345678903", true)]
    [InlineData("12345678901", false)]
    [InlineData("1234567890", false)]
    public void PartitaIva_CheckDigit(string value, bool valid)
    {
        Assert.Equal(valid, ItalyFiles.IsPartitaIva(value));
    }

    [Fact]
    public void Write_NamesEachFileWithTheNextProgressive()
    {
        var (data, invoice) = ItalyTestData.Company();
        var module = ItalyTestData.Module();
        var settings = ItalyTestData.Settings(data);

        var first = module.Write(data, ItalyTestData.Document(data, invoice), new EInvoiceRecord());
        var second = module.Write(data, ItalyTestData.Document(data, invoice), new EInvoiceRecord());
        settings.LastProgressive = 35;
        var third = module.Write(data, ItalyTestData.Document(data, invoice), new EInvoiceRecord());

        Assert.Equal("IT01234567897_00001.xml", first.FileName);
        Assert.Equal("IT01234567897_00002.xml", second.FileName);
        Assert.Equal("IT01234567897_00010.xml", third.FileName);
        Assert.Equal(EInvoiceFormat.FatturaPa, first.Format);
        Assert.Equal("00002", Root(second.Content).Element("FatturaElettronicaHeader")!.Element("DatiTrasmissione")!.Element("ProgressivoInvio")!.Value);
        Assert.Equal("IT01234567897_00011.xml", ItalyFiles.NextFileName(data));
    }

    [Fact]
    public void Forfettario_GetsRF19NaturaN22AndTheStampDuty()
    {
        var (data, invoice) = ItalyTestData.Company("IT:forfettario", forfettario: true);
        Assert.True(ItalyStampDuty.Sync(data, invoice, ItalyTestData.Rules));
        var document = ItalyTestData.Document(data, invoice);
        var xml = FatturaPaWriter.Write(document);

        Assert.Empty(ItalyChecks.Run(document));
        Assert.Empty(ItalyTestData.Validate(xml));
        var root = Root(xml);
        Assert.Equal("RF19", root.Descendants("RegimeFiscale").Single().Value);
        Assert.Equal("2.00", General(xml).Element("DatiBollo")!.Element("ImportoBollo")!.Value);
        var rows = root.Descendants("DettaglioLinee").ToList();
        Assert.Equal(["N2.2", "N2.2", "N1"], rows.Select(r => r.Element("Natura")!.Value));
        Assert.Equal("Imposta di bollo", rows[2].Element("Descrizione")!.Value);
        Assert.Equal("3152.00", General(xml).Element("ImportoTotaleDocumento")!.Value);
        var forfettario = root.Descendants("DatiRiepilogo").Single(r => r.Element("Natura")!.Value == "N2.2");
        Assert.StartsWith("Operazione senza applicazione dell'IVA, regime forfetario", forfettario.Element("RiferimentoNormativo")!.Value);
    }

    [Fact]
    public void StampDuty_IsNotDueOnSmallOrTaxedInvoices()
    {
        var (data, invoice) = ItalyTestData.Company();
        Assert.False(ItalyStampDuty.Sync(data, invoice, ItalyTestData.Rules));
        Assert.Null(ItalyTestData.Document(data, invoice).Country.Italy!.StampDuty);

        var (small, smallInvoice) = ItalyTestData.Company("IT:forfettario", forfettario: true);
        smallInvoice.LineItems.RemoveAt(1);
        smallInvoice.LineItems[0].UnitPrice = 77.47m;
        Assert.False(ItalyStampDuty.IsDue(small, smallInvoice, ItalyTestData.Rules));
        smallInvoice.LineItems[0].UnitPrice = 77.48m;
        Assert.True(ItalyStampDuty.IsDue(small, smallInvoice, ItalyTestData.Rules));
    }

    [Fact]
    public void WithholdingAndPensionFund_AreWorkedOutAndAddUp()
    {
        var (data, invoice) = ItalyTestData.Company();
        invoice.EInvoiceDetails = new InvoiceEInvoiceDetails
        {
            ItalyWithholding = new EInvoiceItalyWithholding { Type = "RT01", Rate = 20m, PaymentReason = "A" },
            ItalyPensionFund = new EInvoiceItalyPensionFund { Type = "TC22", Rate = 4m }
        };
        var document = ItalyTestData.Document(data, invoice);
        var xml = FatturaPaWriter.Write(document);

        Assert.Empty(ItalyTestData.Validate(xml));
        var fund = document.Country.Italy!.PensionFund!;
        Assert.Equal(3150m, fund.Base);
        Assert.Equal(126m, fund.Amount);
        Assert.Equal(22m, fund.VatRate);
        Assert.Equal(655.20m, document.Country.Italy.Withholding!.Amount);

        var summary = Root(xml).Descendants("DatiRiepilogo").Single();
        Assert.Equal("3276.00", summary.Element("ImponibileImporto")!.Value);
        Assert.Equal("720.72", summary.Element("Imposta")!.Value);
        Assert.Equal("3996.72", General(xml).Element("ImportoTotaleDocumento")!.Value);
        Assert.Equal("3341.52", Root(xml).Descendants("ImportoPagamento").Single().Value);
        Assert.All(Root(xml).Descendants("DettaglioLinee"), r => Assert.Equal("SI", r.Element("Ritenuta")!.Value));
        Assert.Equal(0m, invoice.EInvoiceDetails.ItalyWithholding.Amount);
    }

    [Fact]
    public void Consumer_IsIdentifiedByCodiceFiscale()
    {
        var (data, invoice) = ItalyTestData.Company();
        var customer = data.Customers[0];
        customer.CompanyName = null;
        customer.TaxNumber = "BLDRFL86E05I452D";
        customer.EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true };
        var document = ItalyTestData.Document(data, invoice);
        var xml = FatturaPaWriter.Write(document);

        Assert.Empty(ItalyChecks.Run(document));
        Assert.Empty(ItalyTestData.Validate(xml));
        var buyer = Root(xml).Element("FatturaElettronicaHeader")!.Element("CessionarioCommittente")!.Element("DatiAnagrafici")!;
        Assert.Null(buyer.Element("IdFiscaleIVA"));
        Assert.Equal("BLDRFL86E05I452D", buyer.Element("CodiceFiscale")!.Value);
        Assert.Equal("0000000", Root(xml).Descendants("CodiceDestinatario").Single().Value);
    }

    [Fact]
    public void Checks_CatchWhatSdiWouldReject()
    {
        var (data, invoice) = ItalyTestData.Company();
        data.Customers[0].TaxNumber = "IT12345678901";
        data.Customers[0].EInvoicing = new CustomerEInvoiceDetails { CodiceDestinatario = "12", Pec = "sdi01@pec.fatturapa.it" };
        var codes = ItalyChecks.Run(ItalyTestData.Document(data, invoice)).Select(p => p.Code).ToList();

        Assert.Contains("00305", codes);
        Assert.Contains("00311", codes);

        var (noId, noIdInvoice) = ItalyTestData.Company();
        noId.Customers[0].TaxNumber = string.Empty;
        noId.Customers[0].EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true, Pec = "sdi01@pec.fatturapa.it" };
        var problems = ItalyChecks.Run(ItalyTestData.Document(noId, noIdInvoice));
        Assert.Contains(problems, p => p.Code == "00417" && p.Field!.Target == EInvoiceFieldTarget.Customer);
        Assert.Contains(problems, p => p.Code == "00330");
    }

    [Fact]
    public void CreditAndDebitNotes_AreTD04AndTD05AndCiteTheInvoice()
    {
        var (data, invoice) = ItalyTestData.Company();
        invoice.InvoiceNumber = "41/2026";
        var options = new EInvoiceBuildOptions { Rules = ItalyTestData.Rules };
        var credit = EInvoiceBuilder.FromCorrection(data, invoice, [invoice.LineItems[0].Clone()], EInvoiceTypeCodes.CreditNote,
            "NC1/2026", new DateTime(2026, 12, 20), "Rimborso parziale", null, options);
        var debit = EInvoiceBuilder.FromCorrection(data, invoice, [.. invoice.LineItems.Select(l => l.Clone()), new LineItem { Description = "Extra", Quantity = 1, UnitPrice = 100m, TaxCodeId = "IT:standard" }],
            EInvoiceTypeCodes.DebitNote, "ND1/2026", new DateTime(2026, 12, 20), "Lavoro aggiuntivo", null, options);
        var module = ItalyTestData.Module();
        module.Prepare(data, credit);
        module.Prepare(data, debit);
        var creditXml = FatturaPaWriter.Write(credit);
        var debitXml = FatturaPaWriter.Write(debit);

        Assert.Empty(ItalyTestData.Validate(creditXml));
        Assert.Empty(ItalyTestData.Validate(debitXml));
        Assert.Equal("TD04", General(creditXml).Element("TipoDocumento")!.Value);
        Assert.Equal("TD05", General(debitXml).Element("TipoDocumento")!.Value);
        Assert.Equal("41/2026", Root(creditXml).Descendants("DatiFattureCollegate").Single().Element("IdDocumento")!.Value);
        Assert.Contains(General(creditXml).Elements("Causale"), c => c.Value == "Rimborso parziale");
    }

    [Fact]
    public void SelfInvoiceForAPurchaseFromAbroad_PassesTheSchemaWithTheBuyerSending()
    {
        var (data, invoice) = ItalyTestData.Company();
        var document = ItalyTestData.Document(data, invoice);
        (document.Seller, document.Buyer) = (document.Buyer, document.Seller);
        document.Seller.VatId = "FR40303265045";
        document.Seller.Address = new EInvoiceAddress { Line1 = "1 rue de Rivoli", City = "Paris", PostCode = "75001", CountryCode = "FR" };
        document.Country.Italy!.DocumentType = "TD17";
        ItalyTestData.Module().Prepare(data, document);
        var file = ItalyTestData.Module().Write(data, document, new EInvoiceRecord());

        Assert.Empty(ItalyChecks.Run(document));
        Assert.Empty(ItalyTestData.Validate(file.Content));
        Assert.StartsWith("IT01234567897_", file.FileName);
        var header = Root(file.Content).Element("FatturaElettronicaHeader")!;
        Assert.Equal("01234567897", header.Element("DatiTrasmissione")!.Element("IdTrasmittente")!.Element("IdCodice")!.Value);
        Assert.Equal("RF18", header.Descendants("RegimeFiscale").Single().Value);

        document.Seller.VatId = "IT" + ItalyTestData.CustomerPartitaIva;
        Assert.Contains(ItalyChecks.Run(document), p => p.Code == "00473");
    }

    [Fact]
    public void SelfInvoice_FromAPurchaseAbroad_AddsItalianVat()
    {
        var (data, _) = ItalyTestData.Company();
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-1", Name = "Cloudy SAS", TaxNumber = "FR40303265045",
            Address = new Address { Street = "1 rue de Rivoli", City = "Paris", ZipCode = "75001", Country = "France" }
        });
        var purchase = new Expense
        {
            Id = "EXP-1", SupplierId = "SUP-1", Date = new DateTime(2026, 12, 3), ReferenceNumber = "F-2026-118",
            LineItems = [new LineItem { Description = "Hosting dicembre", Quantity = 1, UnitPrice = 100m, TaxCodeId = "IT:reverse-charge-purchase" }]
        };

        var document = ItalySelfInvoices.FromPurchase(data, purchase, "TD17", "AF1/2026", new DateTime(2026, 12, 10), ItalyTestData.Rules);
        ItalyTestData.Module().Prepare(data, document);
        var file = ItalyTestData.Module().Write(data, document, new EInvoiceRecord());

        Assert.Empty(ItalyChecks.Run(document));
        Assert.Empty(ItalyTestData.Validate(file.Content));
        var root = Root(file.Content);
        Assert.Equal("FR", root.Element("FatturaElettronicaHeader")!.Element("CedentePrestatore")!.Descendants("IdPaese").First().Value);
        Assert.Equal("22.00", root.Descendants("DatiRiepilogo").Single().Element("AliquotaIVA")!.Value);
        Assert.Equal("22.00", root.Descendants("DatiRiepilogo").Single().Element("Imposta")!.Value);
        Assert.Equal("F-2026-118", root.Descendants("DatiFattureCollegate").Single().Element("IdDocumento")!.Value);
    }

    [Collection(EInvoicingStaticsCollection.Name)]
    public class Issuing
    {
        [Fact]
        public void HealthInvoiceToAPatient_IsNotNeeded()
        {
            using var scope = new EInvoicingScope();
            EInvoiceModules.Override(EInvoiceCountry.Italy, ItalyTestData.Module());
            try
            {
                var (data, invoice) = ItalyTestData.Company("IT:healthcare");
                data.Invoices.Clear();
                data.Customers[0].TaxNumber = "BLDRFL86E05I452D";
                data.Customers[0].EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true };
                invoice.IssueDate = EInvoicingKit.IssueDay;
                invoice.DueDate = EInvoicingKit.IssueDay;
                invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { ItalyHealthToPatient = true };

                var issue = EInvoicingKit.Issue(data, invoice);

                Assert.Equal(EInvoiceStatus.NotNeeded, issue.Record!.Status);
                Assert.Null(issue.Record.File);
            }
            finally
            {
                EInvoiceModules.Override(EInvoiceCountry.Italy, null);
            }
        }

        [Fact]
        public void FileRoute_SavesTheFileAndCountsTheProgressive()
        {
            using var scope = new EInvoicingScope();
            EInvoiceModules.Override(EInvoiceCountry.Italy, ItalyTestData.Module());
            try
            {
                var (data, invoice) = ItalyTestData.Company();
                data.Invoices.Clear();
                invoice.IssueDate = EInvoicingKit.IssueDay;
                invoice.DueDate = EInvoicingKit.IssueDay.AddDays(30);
                ItalyTestData.Settings(data).Route = EInvoiceRouteChoice.FileExport;

                var issue = EInvoicingKit.Issue(data, invoice);

                Assert.Equal(EInvoiceStatus.Exported, issue.Record!.Status);
                Assert.Equal(EInvoiceRouteKind.FileExport, issue.Record.Route);
                Assert.Equal("IT01234567897_00001.xml", issue.Record.FileName);
                Assert.Equal(1, ItalyTestData.Settings(data).LastProgressive);
                Assert.Empty(ItalyTestData.Validate(issue.Record.File!));
            }
            finally
            {
                EInvoiceModules.Override(EInvoiceCountry.Italy, null);
            }
        }
    }
}
