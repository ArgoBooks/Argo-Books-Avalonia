using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.AccountantExports;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.AccountantExports;

/// <summary>The POHODA XML file a Czech accountant imports, checked against Stormware's own XSD schemas for XML version 2.</summary>
[Collection("ExchangeRateSingleton")]
public class PohodaExportTests
{
    private const string Ico = "08763453";
    private static readonly DateTime YearStart = new(2027, 1, 1);
    private static readonly DateTime YearEnd = new(2027, 12, 31);
    private static readonly Lazy<SalesTaxRulesService> Rules = new(() => SalesTaxTestRules.Service("CZ"));
    private static readonly Lazy<XmlSchemaSet> Schemas = new(LoadSchemas);
    private static readonly Lock Gate = new();

    private static readonly XNamespace Dat = PohodaXml.DataNamespace;
    private static readonly XNamespace Inv = PohodaXml.InvoiceNamespace;
    private static readonly XNamespace Bnk = PohodaXml.BankNamespace;
    private static readonly XNamespace Adb = PohodaXml.AddressBookNamespace;
    private static readonly XNamespace Typ = PohodaXml.TypeNamespace;
    private static readonly XNamespace Ftr = PohodaXml.FilterNamespace;

    // ---- Sample businesses ----

    /// <summary>A Brno graphic designer: two invoices, a draft and a cancelled one, four expenses and two payments in 2027.</summary>
    private static CompanyData Designer(bool payer, SalesTaxFrequency frequency = SalesTaxFrequency.Monthly)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Jana Dvořáková";
        company.Country = "Czechia";
        company.Czech = new CompanyCzech { Ico = Ico, BankAccount = "19-2000145399/0800" };
        data.Settings.Localization.Currency = "CZK";
        if (payer)
            company.SalesTaxRegistrations.Add(new TaxRegistration
            {
                Id = "REG-CZ", Country = "CZ", AgencyId = CzechIds.VatAgencyId, IsHome = true, Number = "CZ8857121009", Frequency = frequency
            });

        data.Customers.Add(new Customer
        {
            Id = "CUS-1", Name = "Pekárna U Mlýna s.r.o.", Email = "objednavky@pekarnaumlyna.cz", TaxNumber = "CZ27049183",
            Address = new Address { Street = "Mlýnská 12", City = "Brno", ZipCode = "602 00", Country = "Czechia" },
            EInvoicing = new CustomerEInvoiceDetails { LegalId = "27049183" }
        });
        data.Customers.Add(new Customer
        {
            Id = "CUS-2", Name = "Eva Nováková", CompanyName = "Kavárna Na Rohu s.r.o.",
            Address = new Address { Street = "Hlavná 4", City = "Bratislava", ZipCode = "811 01", Country = "Slovakia" },
            EInvoicing = new CustomerEInvoiceDetails { LegalId = "25188071" }
        });
        data.Suppliers.Add(new Supplier { Id = "SUP-1", Name = "Coworking Brno Střed s.r.o.", TaxNumber = "CZ12345678", Address = Place("Veveří 9", "Brno") });
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-2", Name = "Adobe Systems Software Ireland Ltd", TaxNumber = "IE6364992H", Website = "adobe.com",
            Address = new Address { City = "Dublin", Country = "Ireland" }
        });
        data.Suppliers.Add(new Supplier { Id = "SUP-3", Name = "Restaurace U Bílého koníčka", Address = Place("Náměstí Svobody 1", "Brno") });
        data.Suppliers.Add(new Supplier { Id = "SUP-4", Name = "Tiskárna Helbich a.s.", TaxNumber = "25317075", Address = Place("Valchařská 36", "Brno") });

        var standard = payer ? "CZ:standard" : "CZ:none";
        var reduced = payer ? "CZ:reduced" : "CZ:none";
        AddInvoice(data, "INV-1", "2027001", "CUS-1", new DateTime(2027, 1, 4), InvoiceStatus.Paid,
            Line("Shop front logo", 1, 12_500m, standard), Line("Price card artwork", 6, 950m, reduced, "hod"));
        AddInvoice(data, "INV-2", "2027002", "CUS-2", new DateTime(2027, 2, 10), InvoiceStatus.Paid,
            Line("Menu design", 1, 8_900m, standard));
        AddInvoice(data, "INV-3", "2027003", "CUS-1", new DateTime(2027, 3, 2), InvoiceStatus.Draft, Line("Draft work", 1, 1_000m, standard));
        AddInvoice(data, "INV-4", "2027004", "CUS-1", new DateTime(2027, 3, 3), InvoiceStatus.Cancelled, Line("Cancelled work", 1, 2_000m, standard));

        data.Payments.Add(new Payment
        {
            Id = "PAY-1", InvoiceId = "INV-1", CustomerId = "CUS-1", Date = new DateTime(2027, 1, 15), Amount = data.GetInvoice("INV-1")!.Total,
            OriginalCurrency = "CZK", PaymentMethod = PaymentMethod.BankTransfer
        });
        data.Payments.Add(new Payment
        {
            Id = "PAY-2", InvoiceId = "INV-2", CustomerId = "CUS-2", Date = new DateTime(2027, 2, 20), Amount = data.GetInvoice("INV-2")!.Total,
            OriginalCurrency = "CZK", PaymentMethod = PaymentMethod.Cash
        });

        data.Expenses.Add(Spend("EXP-1", "SUP-1", new DateTime(2027, 1, 5), "Coworking desk", 4_500m, "CZ:standard", 21m, PaymentMethod.BankTransfer, "FV2027-118"));
        data.Expenses.Add(Spend("EXP-2", "SUP-2", new DateTime(2027, 1, 8), "Adobe Creative Cloud", 1_449m, "CZ:reverse-charge-purchase", 21m, PaymentMethod.BankTransfer, "IE-55120", reverseCharge: true));
        data.Expenses.Add(Spend("EXP-3", "SUP-3", new DateTime(2027, 1, 20), "Lunch with a client", 560m, "CZ:meals-reduced", 12m, PaymentMethod.Cash, null, claimable: false));
        var bill = Spend("EXP-4", "SUP-4", new DateTime(2027, 2, 14), "Print proofs", 2_420m, "CZ:standard", 21m, PaymentMethod.BankTransfer, "2027/0451");
        bill.DueDate = new DateTime(2027, 2, 28);
        bill.PaidDate = new DateTime(2027, 3, 1);
        data.Expenses.Add(bill);
        return data;
    }

    private static Address Place(string street, string city) => new() { Street = street, City = city, ZipCode = "602 00", Country = "Czechia" };

    private static LineItem Line(string description, decimal quantity, decimal unitPrice, string code, string unit = "") =>
        new() { Description = description, Quantity = quantity, UnitPrice = unitPrice, TaxCodeId = code, Unit = unit };

    private static void AddInvoice(CompanyData data, string id, string number, string customer, DateTime issued, InvoiceStatus status, params LineItem[] lines)
    {
        var invoice = new Invoice
        {
            Id = id, InvoiceNumber = number, CustomerId = customer, IssueDate = issued, DueDate = issued.AddDays(14),
            OriginalCurrency = "CZK", LineItems = [.. lines], Status = status
        };
        InvoiceMath.RecomputeCodedTax(invoice, new TaxCodeCatalog(data, Rules.Value));
        data.Invoices.Add(invoice);
    }

    /// <summary>An expense whose price includes the VAT, with the tax part Argo records for its code.</summary>
    private static Expense Spend(string id, string supplier, DateTime date, string description, decimal gross, string code, decimal percent,
        PaymentMethod method, string? reference, bool reverseCharge = false, bool claimable = true)
    {
        var vat = reverseCharge ? 0m : Math.Round(gross - gross / (1m + percent / 100m), 2, MidpointRounding.AwayFromZero);
        var selfAssessed = Math.Round(gross * percent / 100m, 2, MidpointRounding.AwayFromZero);
        return new Expense
        {
            Id = id, SupplierId = supplier, Date = date, Description = description, OriginalCurrency = "CZK",
            ReferenceNumber = reference ?? "", PaymentMethod = method, PricesIncludeTax = true,
            LineItems = [new LineItem { Description = description, Quantity = 1, UnitPrice = gross, TaxCodeId = code }],
            Amount = gross, TaxAmount = vat, Total = gross,
            TaxParts =
            [
                new RecordedTaxPart
                {
                    AgencyId = CzechIds.VatAgencyId, PartId = percent == 21m ? "cz-vat" : "cz-vat-reduced", Name = "VAT", Percent = percent,
                    Taxable = reverseCharge ? gross : gross - vat, Amount = reverseCharge ? selfAssessed : vat,
                    ReverseCharge = reverseCharge, ClaimableShare = claimable ? 1m : 0m
                }
            ]
        };
    }

    private static PohodaExport Year(CompanyData data, Func<string, string, DateTime, decimal?>? rate = null) =>
        PohodaExportBuilder.Build(data, YearStart, YearEnd, Rules.Value, rate);

    private static byte[] Write(PohodaExport export, PohodaBooks books = PohodaBooks.TaxRecords, PohodaParts parts = PohodaParts.All)
    {
        using var stream = new MemoryStream();
        PohodaXml.Write(stream, export, Ico, books, parts, YearStart, YearEnd);
        return stream.ToArray();
    }

    private static XDocument Parse(byte[] file) => XDocument.Parse(PohodaXml.Encoding.GetString(file));

    // ---- Schemas ----

    // Stormware publishes the schemas in Windows-1250, so each is decoded here and read as text with no import ever fetched.
    private static XmlSchemaSet LoadSchemas()
    {
        var set = new XmlSchemaSet { XmlResolver = null };
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Pohoda"), "*.xsd").OrderBy(f => f, StringComparer.Ordinal))
        {
            using var text = new StringReader(PohodaXml.Encoding.GetString(File.ReadAllBytes(file)));
            using var reader = XmlReader.Create(text, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            set.Add(null, reader);
        }

        set.Compile();
        return set;
    }

    /// <summary>The schema errors and warnings in the data pack and in each record it carries, which data-package.xsd itself skips.</summary>
    private static List<string> SchemaProblems(byte[] file)
    {
        var problems = new List<string>();
        var document = XDocument.Parse(PohodaXml.Encoding.GetString(file), LoadOptions.SetLineInfo);
        var records = document.Root!.Elements(Dat + "dataPackItem").Select(i => i.Elements().Single()).ToList();
        lock (Gate)
        {
            void Report(object? sender, ValidationEventArgs e) =>
                problems.Add(sender is IXmlLineInfo line && line.HasLineInfo() ? $"line {line.LineNumber}: {e.Message}" : e.Message);

            document.Validate(Schemas.Value, Report);
            foreach (var record in records)
                new XDocument(new XElement(record)).Validate(Schemas.Value, Report);
        }

        return problems;
    }

    private static decimal Number(XElement? element) => decimal.Parse(element!.Value, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static List<XElement> Invoices(XDocument document, string type) =>
        document.Descendants(Inv + "invoice").Where(i => i.Element(Inv + "invoiceHeader")!.Element(Inv + "invoiceType")!.Value == type).ToList();

    private static decimal ItemsTotal(XElement invoice) =>
        invoice.Descendants(Inv + "invoiceItem").Sum(item =>
        {
            var amounts = item.Element(Inv + "homeCurrency") ?? item.Element(Inv + "foreignCurrency");
            return Number(amounts!.Element(Typ + "price")) + Number(amounts.Element(Typ + "priceVAT"));
        });

    // ---- Tests ----

    [Fact]
    public void ANonPayersYear_IsMarkedNotIncludedInVat_AndPassesStormwaresSchemas()
    {
        var data = Designer(payer: false);
        var export = Year(data);

        Assert.Equal(["INV-1", "INV-2"], export.Issued.Select(i => i.Id));
        Assert.Equal(["EXP-1", "EXP-2", "EXP-3", "EXP-4"], export.Received.Select(i => i.Id));
        Assert.Equal(["EXP-1", "EXP-2", "PAY-1", "EXP-4"], export.Movements.Select(m => m.Id));
        Assert.Equal(6, export.Contacts.Count);

        var file = Write(export);
        Assert.Empty(SchemaProblems(file));

        var document = Parse(file);
        Assert.Equal(Ico, document.Root!.Attribute("ico")!.Value);
        Assert.Equal("2.0", document.Root.Attribute("version")!.Value);
        Assert.Equal(export.Count(PohodaParts.All), document.Root.Elements(Dat + "dataPackItem").Count());
        Assert.All(document.Descendants(Typ + "classificationVATType"), c => Assert.Equal("nonSubsume", c.Value));
        Assert.All(document.Descendants(Inv + "rateVAT"), r => Assert.Equal("none", r.Value));
        Assert.Empty(document.Descendants(Inv + "dateTax"));
        Assert.All(document.Descendants(Inv + "priceVAT"), v => Assert.Equal(0m, Number(v)));

        var issued = Invoices(document, "issuedInvoice");
        Assert.Equal([data.GetInvoice("INV-1")!.Total, data.GetInvoice("INV-2")!.Total], issued.Select(ItemsTotal));
        Assert.Equal(18_200m, data.GetInvoice("INV-1")!.Total);
        Assert.Equal(["4500", "1449", "560", "2420"], Invoices(document, "receivedInvoice").Select(i => ItemsTotal(i).ToString(CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void APayersLines_CarryTheirRate_AndTheirVatInCrowns()
    {
        var data = Designer(payer: true);
        var export = Year(data);
        var file = Write(export);
        Assert.Empty(SchemaProblems(file));

        var document = Parse(file);
        var first = Invoices(document, "issuedInvoice")[0];
        var header = first.Element(Inv + "invoiceHeader")!;
        Assert.Equal("2027001", header.Element(Inv + "number")!.Element(Typ + "numberRequested")!.Value);
        Assert.Equal("2027001", header.Element(Inv + "symVar")!.Value);
        Assert.Equal("2027-01-04", header.Element(Inv + "dateTax")!.Value);
        Assert.Equal("inland", header.Element(Inv + "classificationVAT")!.Element(Typ + "classificationVATType")!.Value);
        Assert.Equal("27049183", header.Descendants(Typ + "ico").Single().Value);
        Assert.Equal("CZ27049183", header.Descendants(Typ + "dic").Single().Value);

        var items = first.Descendants(Inv + "invoiceItem").ToList();
        Assert.Equal(["high", "low"], items.Select(i => i.Element(Inv + "rateVAT")!.Value));
        Assert.Equal([2_625m, 684m], items.Select(i => Number(i.Element(Inv + "homeCurrency")!.Element(Typ + "priceVAT"))));
        Assert.Equal([12_500m, 5_700m], items.Select(i => Number(i.Element(Inv + "homeCurrency")!.Element(Typ + "price"))));
        Assert.Equal("6", items[1].Element(Inv + "quantity")!.Value);
        Assert.Equal("hod", items[1].Element(Inv + "unit")!.Value);
        Assert.Equal(21_509m, ItemsTotal(first));
        Assert.Equal(data.GetInvoice("INV-1")!.Total, ItemsTotal(first));

        var received = Invoices(document, "receivedInvoice");
        var desk = received[0].Descendants(Inv + "invoiceItem").Single();
        Assert.Equal("true", desk.Element(Inv + "payVAT")!.Value);
        Assert.Equal(780.99m, Number(desk.Element(Inv + "homeCurrency")!.Element(Typ + "priceVAT")));
        Assert.Equal(4_500m, Number(desk.Element(Inv + "homeCurrency")!.Element(Typ + "unitPrice")));
        Assert.Equal("FV2027-118", received[0].Element(Inv + "invoiceHeader")!.Element(Inv + "originalDocument")!.Value);
        Assert.Equal("12345678", received[0].Descendants(Typ + "ico").Single().Value);

        var cloud = received[1].Descendants(Inv + "invoiceItem").Single();
        Assert.Equal("none", cloud.Element(Inv + "rateVAT")!.Value);
        Assert.Contains("Přenesení daňové povinnosti", cloud.Element(Inv + "note")!.Value);
        Assert.Equal("IE", received[1].Descendants(Typ + "country").Single().Element(Typ + "ids")!.Value);

        var lunch = received[2].Descendants(Inv + "invoiceItem").Single();
        Assert.Equal("none", lunch.Element(Inv + "rateVAT")!.Value);
        Assert.Equal(560m, Number(lunch.Element(Inv + "homeCurrency")!.Element(Typ + "price")));
        Assert.Equal("nonSubsume", lunch.Element(Inv + "classificationVAT")!.Element(Typ + "classificationVATType")!.Value);

        foreach (var (invoice, record) in received.Zip(export.Received))
            Assert.Equal(data.Expenses.Single(e => e.Id == record.Id).Total, ItemsTotal(invoice));
    }

    [Fact]
    public void TheFile_IsWindows1250_AndKeepsCzechLetters()
    {
        var data = Designer(payer: false);
        data.Customers[1].Name = "Жанна Новак";
        var file = Write(Year(data));

        var declaration = "<?xml version=\"1.0\" encoding=\"windows-1250\"?>";
        Assert.Equal(declaration, System.Text.Encoding.ASCII.GetString(file, 0, declaration.Length));
        var czech = PohodaXml.Encoding.GetBytes("Pekárna U Mlýna");
        Assert.True(file.AsSpan().IndexOf(czech) >= 0, "Czech letters are written as Windows-1250 bytes.");
        Assert.Contains("&#x416;", System.Text.Encoding.ASCII.GetString(file));
        Assert.Contains(Parse(file).Descendants(Typ + "name"), n => n.Value == "Жанна Новак");
        Assert.Empty(SchemaProblems(file));
    }

    [Fact]
    public void TaxRecordsAndDoubleEntry_PutThePairingSymbolWhereEachKeepsIt()
    {
        var export = Year(Designer(payer: true));

        var taxRecords = Write(export, PohodaBooks.TaxRecords);
        Assert.Empty(SchemaProblems(taxRecords));
        var simple = Parse(taxRecords);
        var payment = simple.Descendants(Bnk + "bank").Single(b => b.Descendants(Bnk + "bankType").Single().Value == "receipt");
        Assert.Equal("2027001", payment.Element(Bnk + "bankHeader")!.Element(Bnk + "symPar")!.Value);
        Assert.Equal(21_509m, Number(payment.Element(Bnk + "bankSummary")!.Element(Bnk + "homeCurrency")!.Element(Typ + "priceNone")));
        Assert.Empty(simple.Descendants(Bnk + "bankDetail"));
        Assert.Empty(simple.Descendants(Inv + "symPar"));

        var doubleEntry = Write(export, PohodaBooks.DoubleEntry);
        Assert.Empty(SchemaProblems(doubleEntry));
        var full = Parse(doubleEntry);
        var first = Invoices(full, "issuedInvoice")[0].Element(Inv + "invoiceHeader")!;
        Assert.Equal("2027001", first.Element(Inv + "symPar")!.Value);
        var line = full.Descendants(Bnk + "bank").Single(b => b.Descendants(Bnk + "bankType").Single().Value == "receipt").Descendants(Bnk + "bankItem").Single();
        Assert.Equal("2027001", line.Element(Bnk + "symPar")!.Value);
        Assert.Equal(21_509m, Number(line.Element(Bnk + "homeCurrency")!.Element(Bnk + "unitPrice")));
        Assert.Empty(full.Descendants(Bnk + "bankHeader").Elements(Bnk + "symPar"));
        Assert.Equal(["expense", "expense", "receipt", "expense"], full.Descendants(Bnk + "bankType").Select(t => t.Value));
    }

    [Fact]
    public void AVatPayer_CanExportTheMonthOrQuarterOfOneReturn()
    {
        var monthly = Designer(payer: true);
        var (frequency, months) = PohodaPeriods.ReturnPeriods(monthly, YearStart, YearEnd);
        Assert.Equal(SalesTaxFrequency.Monthly, frequency);
        Assert.Equal(12, months.Count);
        Assert.Equal((new DateTime(2027, 2, 1), new DateTime(2027, 2, 28)), (months[1].Start, months[1].End));

        var february = PohodaExportBuilder.Build(monthly, months[1].Start, months[1].End, Rules.Value);
        Assert.Equal(["INV-2"], february.Issued.Select(i => i.Id));
        Assert.Equal(["EXP-4"], february.Received.Select(i => i.Id));
        Assert.Empty(february.Movements);
        Assert.Equal(["C:CUS-2", "S:SUP-4"], february.Contacts.Select(c => c.Id).Order(StringComparer.Ordinal));

        var (_, quarters) = PohodaPeriods.ReturnPeriods(Designer(payer: true, SalesTaxFrequency.Quarterly), YearStart, YearEnd);
        Assert.Equal([new DateTime(2027, 1, 1), new DateTime(2027, 4, 1), new DateTime(2027, 7, 1), new DateTime(2027, 10, 1)], quarters.Select(q => q.Start));
        Assert.Empty(PohodaPeriods.ReturnPeriods(Designer(payer: false), YearStart, YearEnd).Periods);
    }

    [Fact]
    public void AnInvoiceInEuros_CarriesItsCurrencyAndRate_OrWaitsForTheRate()
    {
        var data = Designer(payer: true);
        AddInvoice(data, "INV-5", "2027005", "CUS-2", new DateTime(2027, 4, 6), InvoiceStatus.Sent, Line("Menu translation", 2, 150m, "CZ:standard"));
        data.GetInvoice("INV-5")!.OriginalCurrency = "EUR";

        var waiting = Year(data);
        Assert.Equal(1, waiting.WaitingForRates);
        Assert.DoesNotContain(waiting.Issued, i => i.Id == "INV-5");

        var export = Year(data, (from, to, _) => from == "EUR" && to == "CZK" ? 25.12m : null);
        var file = Write(export);
        Assert.Empty(SchemaProblems(file));
        var euros = Invoices(Parse(file), "issuedInvoice").Single(i => i.Descendants(Typ + "numberRequested").Single().Value == "2027005");
        var summary = euros.Element(Inv + "invoiceSummary")!.Element(Inv + "foreignCurrency")!;
        Assert.Equal("EUR", summary.Element(Typ + "currency")!.Element(Typ + "ids")!.Value);
        Assert.Equal("25.12", summary.Element(Typ + "rate")!.Value);
        var item = euros.Descendants(Inv + "invoiceItem").Single();
        Assert.Null(item.Element(Inv + "homeCurrency"));
        Assert.Equal(63m, Number(item.Element(Inv + "foreignCurrency")!.Element(Typ + "priceVAT")));
        Assert.Equal(363m, ItemsTotal(euros));
    }

    [Fact]
    public void PartsLeftOut_StayOutOfTheFile_AndTheCountMatches()
    {
        var export = Year(Designer(payer: false));
        using var stream = new MemoryStream();
        var written = PohodaXml.Write(stream, export, Ico, PohodaBooks.TaxRecords, PohodaParts.IssuedInvoices | PohodaParts.Contacts, YearStart, YearEnd);
        var document = Parse(stream.ToArray());

        Assert.Equal(export.Count(PohodaParts.IssuedInvoices | PohodaParts.Contacts), written);
        Assert.Equal(2 + 6, written);
        Assert.Equal(written, document.Root!.Elements(Dat + "dataPackItem").Count());
        Assert.Empty(document.Descendants(Bnk + "bank"));
        Assert.Empty(Invoices(document, "receivedInvoice"));

        var addresses = document.Descendants(Adb + "addressbook").ToList();
        var bakery = addresses.Single(a => a.Descendants(Typ + "company").Single().Value == "Pekárna U Mlýna s.r.o.");
        Assert.Equal("27049183", bakery.Descendants(Ftr + "ico").Single().Value);
        Assert.Equal("true", bakery.Element(Adb + "addressbookHeader")!.Element(Adb + "p2")!.Value);
        Assert.Equal("SK", addresses.Single(a => a.Descendants(Typ + "company").Single().Value == "Kavárna Na Rohu s.r.o.")
            .Descendants(Typ + "country").Single().Element(Typ + "ids")!.Value);
        Assert.Contains(addresses, a => a.Element(Adb + "addressbookHeader")!.Element(Adb + "p1")?.Value == "true"
                                        && a.Descendants(Ftr + "company").SingleOrDefault()?.Value == "Restaurace U Bílého koníčka");
        Assert.Empty(SchemaProblems(stream.ToArray()));
    }

    [Theory]
    [InlineData(21, "2027-01-01", "high", null)]
    [InlineData(12, "2027-01-01", "low", null)]
    [InlineData(15, "2023-06-01", "low", null)]
    [InlineData(10, "2023-06-01", "third", null)]
    [InlineData(15, "2027-01-01", "historyHigh", 15)]
    [InlineData(0, "2027-01-01", "none", null)]
    public void EachPercent_MapsToTheRatePohodaReadsOnTheTaxDate(int percent, string date, string rate, int? historic)
    {
        var mapped = PohodaXml.RateVat(percent, DateTime.Parse(date, CultureInfo.InvariantCulture));
        Assert.Equal(rate, mapped.Rate);
        Assert.Equal(historic, mapped.Historic is { } h ? (int)h : null);
    }
}
