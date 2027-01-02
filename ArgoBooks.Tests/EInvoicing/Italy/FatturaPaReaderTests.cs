using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Common;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Italian;

/// <summary>The FatturaPA reader on SdI's official samples, and Argo's own files read back with nothing lost.</summary>
public class FatturaPaReaderTests
{
    private static EInvoiceDocument Sample(string name) => new FatturaPaReader().Read(ItalyTestData.FixtureBytes(name));

    private static (string Name, decimal Quantity, decimal Price, decimal Net, decimal? Rate, string Category)[] Lines(EInvoiceDocument document) =>
        document.Lines.Select(l => (l.Name, l.Quantity, l.NetPrice, l.NetAmount, l.VatRate, l.VatCategory)).ToArray();

    private static (decimal Rate, string Category, decimal Taxable, decimal Tax)[] Breakdown(EInvoiceDocument document) =>
        document.VatBreakdown.Select(v => (v.Rate, v.Category, v.TaxableAmount, v.TaxAmount)).OrderByDescending(v => v.Rate).ToArray();

    private static (string? Line1, string? PostCode, string? City, string? Subdivision, string Country) Address(EInvoiceParty party) =>
        (party.Address.Line1, party.Address.PostCode, party.Address.City, party.Address.Subdivision, party.Address.CountryCode);

    [Fact]
    public void Fpr01_GivesItsPartiesReferencesLinesSummaryAndPayment()
    {
        var read = Sample("IT01234567890_FPR01.xml");

        Assert.Equal(("123", new DateOnly(2014, 12, 18), "TD01", "EUR"), (read.Number, read.IssueDate, read.Country.Italy!.DocumentType, read.Currency));
        Assert.Equal(("SOCIETA' ALPHA SRL", "IT01234567890", "RF19"), (read.Seller.Name, read.Seller.VatId, read.Country.Italy.RegimeFiscale));
        Assert.Equal(("VIALE ROMA 543", "07100", "SASSARI", "IT-SS", "IT"), Address(read.Seller));
        Assert.Equal(("DITTA BETA", "09876543210"), (read.Buyer.Name, read.Buyer.TaxRegistrationId));
        Assert.Equal(("VIA TORINO 38-B", "00145", "ROMA", "IT-RM", "IT"), Address(read.Buyer));
        Assert.Equal("ABC1234", read.Country.Italy.CodiceDestinatario);
        Assert.Equal(("66685", "123"), (read.OrderReference, read.ContractReference));
        Assert.Equal(2, read.Notes.Count);
        Assert.Equal([("DESCRIZIONE DELLA FORNITURA", 5m, 1m, 5m, (decimal?)22m, EInvoiceVatCategories.Standard)], Lines(read));
        Assert.Equal([(22m, EInvoiceVatCategories.Standard, 5m, 1.10m)], Breakdown(read));
        Assert.Equal((5m, 5m, 1.10m, 6.10m, 6.10m), (read.Totals.LineNetTotal, read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive, read.Totals.Payable));
        Assert.Equal(new DateOnly(2015, 1, 30), read.DueDate);
        Assert.Equal("10", Assert.Single(read.PaymentInstructions).MeansCode);
    }

    [Fact]
    public void Fpr02_GivesThePecRecipientAndBothLines()
    {
        var read = Sample("IT01234567890_FPR02.xml");

        Assert.Equal(("123", "SOCIETA' ALPHA SRL", "BETA GAMMA"), (read.Number, read.Seller.Name, read.Buyer.Name));
        Assert.Equal(("0000000", "betagamma@pec.it"), (read.Country.Italy!.CodiceDestinatario, read.Country.Italy.PecDestinatario));
        Assert.Equal(
            [
                ("LA DESCRIZIONE DELLA FORNITURA PUO' SUPERARE I CENTO CARATTERI CHE RAPPRESENTAVANO IL PRECEDENTE LIMITE DIMENSIONALE. TALE LIMITE NELLA NUOVA VERSIONE E' STATO PORTATO A MILLE CARATTERI",
                    5m, 1m, 5m, (decimal?)22m, EInvoiceVatCategories.Standard),
                ("FORNITURE VARIE PER UFFICIO", 10m, 2m, 20m, (decimal?)22m, EInvoiceVatCategories.Standard)
            ],
            Lines(read));
        // SdI's sample states a taxable amount of 27.00 for lines that add up to 25.00, and the reader keeps each figure as the file gives it.
        Assert.Equal([(22m, EInvoiceVatCategories.Standard, 27m, 5.95m)], Breakdown(read));
        Assert.Equal((25m, 27m, 5.95m, 32.95m, 32.95m), (read.Totals.LineNetTotal, read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive, read.Totals.Payable));
    }

    [Fact]
    public void Fpr03Batch_GivesItsFirstInvoice()
    {
        var read = Sample("IT01234567890_FPR03.xml");

        Assert.Equal(("123", new DateOnly(2014, 12, 18), "ABC1234"), (read.Number, read.IssueDate, read.Country.Italy!.CodiceDestinatario));
        Assert.Equal([5m, 20m], read.Lines.Select(l => l.NetAmount).ToArray());
        Assert.Equal((32.95m, new DateOnly(2015, 1, 30)), (read.Totals.Payable, read.DueDate));
    }

    [Fact]
    public void Fpr03Batch_ReadsEachOfItsInvoices()
    {
        var read = new FatturaPaReader().ReadAll(ItalyTestData.FixtureBytes("IT01234567890_FPR03.xml"));

        Assert.Equal([("123", new DateOnly(2014, 12, 18), 32.95m), ("456", new DateOnly(2014, 12, 20), 2440m)],
            read.Select(d => (d.Number, d.IssueDate, d.Totals.Payable)));
        Assert.All(read, d => Assert.Equal(("IT01234567890", "BETA GAMMA"), (d.Seller.VatId, d.Buyer.Name)));
    }

    [Fact]
    public void ConsumerSample_GivesTheSellersPersonalNameAddressAndEachLine()
    {
        var read = Sample("ITHVQWPH73P42H501Y_00023.xml");

        Assert.Equal(("9876", new DateOnly(2018, 5, 14)), (read.Number, read.IssueDate));
        Assert.Equal(("WINPHON HIVEQ", "IT23333330589", "HVQWPH73P42H501Y"), (read.Seller.Name, read.Seller.VatId, read.Seller.TaxRegistrationId));
        Assert.Equal(("Via del Melo 131", "00100", "Roma", "IT-AG", "IT"), Address(read.Seller));
        Assert.Equal(("Mario Rossi", (string?)null), (read.Buyer.Name, read.Buyer.VatId));
        Assert.Equal(("Via del Corso 45", "00100", "ROMA", "IT-RM", "IT"), Address(read.Buyer));
        Assert.Equal(("0000000", "prova@pec.it"), (read.Country.Italy!.CodiceDestinatario, read.Country.Italy.PecDestinatario));
        Assert.Equal(
            [
                ("Sedie PC", 10m, 38m, 380m, (decimal?)22m, EInvoiceVatCategories.Standard),
                ("Pedane poggiapiedi", 10m, 37.5m, 375m, (decimal?)22m, EInvoiceVatCategories.Standard)
            ],
            Lines(read));
        Assert.Equal([(22m, EInvoiceVatCategories.Standard, 755m, 166.10m)], Breakdown(read));
        Assert.Equal((755m, 755m, 166.10m, 921.10m), (read.Totals.LineNetTotal, read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.Payable));
        Assert.Null(read.DueDate);
        Assert.Empty(read.PaymentInstructions);
    }

    [Fact]
    public void SignedSample_GivesTheSameDetailsAsAPlainFile()
    {
        var read = Sample("ITHVQWPH73P42H501Y_X0024.xml");

        Assert.Equal(("9876", "WINPHON HIVEQ", "IT23333330589", "Mario Rossi"), (read.Number, read.Seller.Name, read.Seller.VatId, read.Buyer.Name));
        Assert.Equal(
            [
                ("DESKTOP", 1m, 545m, 545m, (decimal?)22m, EInvoiceVatCategories.Standard),
                ("Video PC", 1m, 128m, 128m, (decimal?)22m, EInvoiceVatCategories.Standard)
            ],
            Lines(read));
        Assert.Equal([(22m, EInvoiceVatCategories.Standard, 673m, 148.06m)], Breakdown(read));
        Assert.Equal((673m, 148.06m, 821.06m), (read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.Payable));
    }

    [Fact]
    public void ArgosInvoice_ReadsBackWithItsPartiesUnitsNaturaAndSummary()
    {
        var (data, invoice) = ItalyTestData.Company();
        invoice.LineItems =
        [
            new LineItem { Description = "Logo e identità visiva", Quantity = 1, UnitPrice = 1800m, TaxCodeId = "IT:standard" },
            new LineItem { Description = "Ore di consulenza", Quantity = 12, UnitPrice = 65m, TaxCodeId = "IT:standard", Unit = "hr" },
            new LineItem { Description = "Corso di formazione", Quantity = 1, UnitPrice = 60m, TaxCodeId = "IT:exempt" }
        ];
        var document = ItalyTestData.Document(data, invoice);
        var xml = FatturaPaWriter.Write(document);
        var read = new FatturaPaReader().Read(xml);

        Assert.Empty(ItalyTestData.Validate(xml));
        Assert.Equal((document.Seller.Name, document.Seller.VatId, "RSSMRC80A01F205X"), (read.Seller.Name, read.Seller.VatId, read.Seller.TaxRegistrationId));
        Assert.Equal(("Via Roma 10", "20121", "Milano", "IT-MI", "IT"), Address(read.Seller));
        Assert.Equal(("+39021234567", document.Seller.Contact!.Email), (read.Seller.Contact!.Phone, read.Seller.Contact.Email));
        Assert.Equal(("Studio Bianchi Architetti Associati", "IT" + ItalyTestData.CustomerPartitaIva, false), (read.Buyer.Name, read.Buyer.VatId, read.Buyer.IsConsumer));
        Assert.Equal(("Via Garibaldi 3", "10121", "Torino", "IT-TO", "IT"), Address(read.Buyer));
        Assert.Equal(
            [
                ("Logo e identità visiva", 1m, 1800m, 1800m, (decimal?)22m, EInvoiceVatCategories.Standard),
                ("Ore di consulenza", 12m, 65m, 780m, (decimal?)22m, EInvoiceVatCategories.Standard),
                ("Corso di formazione", 1m, 60m, 60m, (decimal?)0m, EInvoiceVatCategories.Exempt)
            ],
            Lines(read));
        Assert.Equal(Lines(document), Lines(read));
        Assert.Equal(["C62", "HUR", "C62"], read.Lines.Select(l => l.UnitCode).ToArray());
        Assert.Equal(["", "", "N4"], read.Lines.Select(l => l.VatCategoryName ?? "").ToArray());
        Assert.Equal([(22m, EInvoiceVatCategories.Standard, 2580m, 567.60m), (0m, EInvoiceVatCategories.Exempt, 60m, 0m)], Breakdown(read));
        Assert.Equal(Breakdown(document), Breakdown(read));
        Assert.Equal("N4", read.VatBreakdown.Single(v => v.Rate == 0).CategoryName);
        Assert.Equal((2640m, 2640m, 567.60m, 3207.60m, 3207.60m), (read.Totals.LineNetTotal, read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive, read.Totals.Payable));
        Assert.Equal((document.Totals.TaxInclusive, document.Totals.Payable), (read.Totals.TaxInclusive, read.Totals.Payable));
        Assert.Equal(document.PaymentInstructions.Single().CreditTransfers.Single().AccountId,
            read.PaymentInstructions.Single().CreditTransfers.Single().AccountId);
        Assert.Equal(("TD01", "RF01"), (read.Country.Italy!.DocumentType, read.Country.Italy.RegimeFiscale));
    }

    [Fact]
    public void ArgosCreditNote_ReadsBackAsATd04CitingTheInvoice()
    {
        var (data, invoice) = ItalyTestData.Company();
        invoice.InvoiceNumber = "41/2026";
        var keptOnlyTheLogo = new[] { invoice.LineItems[0].Clone() };
        var credit = EInvoiceBuilder.FromCorrection(data, invoice, keptOnlyTheLogo, EInvoiceTypeCodes.CreditNote,
            "NC1/2026", new DateTime(2026, 12, 20), "Rimborso parziale", null, new EInvoiceBuildOptions { Rules = ItalyTestData.Rules });
        ItalyTestData.Module().Prepare(data, credit);
        var xml = FatturaPaWriter.Write(credit);
        var read = new FatturaPaReader().Read(xml);

        Assert.Empty(ItalyTestData.Validate(xml));
        Assert.Equal((EInvoiceTypeCodes.CreditNote, "TD04"), (read.TypeCode, read.Country.Italy!.DocumentType));
        Assert.Equal(("NC1/2026", new DateOnly(2026, 12, 20)), (read.Number, read.IssueDate));
        var preceding = Assert.Single(read.PrecedingInvoices);
        Assert.Equal(("41/2026", (DateOnly?)new DateOnly(2026, 12, 15)), (preceding.Number, preceding.IssueDate));
        Assert.Contains(read.Notes, n => n.Text == "Rimborso parziale");
        Assert.Equal(("IT" + ItalyTestData.OwnPartitaIva, "IT" + ItalyTestData.CustomerPartitaIva), (read.Seller.VatId, read.Buyer.VatId));
        Assert.Equal([("Impaginazione catalogo, 32 pagine", 1m, 1350m, 1350m, (decimal?)22m, EInvoiceVatCategories.Standard)], Lines(read));
        Assert.Equal(Lines(credit), Lines(read));
        Assert.Equal([(22m, EInvoiceVatCategories.Standard, 1350m, 297m)], Breakdown(read));
        Assert.Equal((1350m, 297m, 1647m), (read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.Payable));
    }
}
