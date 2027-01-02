using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Czech;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;

namespace ArgoBooks.Tests.EInvoicing.Czechia;

/// <summary>A Prague company on the real Czech rules file, its customer in Brno and an invoice at 21 % and 12 %.</summary>
internal static class CzechTestKit
{
    public const string SellerIco = "27082440";
    public const string SellerDic = "CZ27082440";
    public const string BuyerIco = "25596641";
    public const string BuyerDic = "CZ25596641";
    public const string Account = "19-2000145399/0800";
    public const string RegisterEntry = "Zapsaná v obchodním rejstříku vedeném Městským soudem v Praze, oddíl C, vložka 12345";
    public static readonly DateTime IssueDay = new(2027, 3, 10);

    private static readonly Lazy<SalesTaxRulesService> Service = new(() => SalesTaxTestRules.Service("CZ"));

    /// <summary>The build options with the real Czech rules and the given rate to crowns for any other currency.</summary>
    public static EInvoiceBuildOptions Options(decimal? rateToCrowns = 25.125m) => new() { Rules = Service.Value, TaxCurrencyRate = _ => rateToCrowns };

    public static CompanyData Company(bool vatPayer = true)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Příklad s.r.o.";
        company.Address = "Vinohradská 1234/56";
        company.City = "Praha";
        company.PostalCode = "120 00";
        company.Country = "Czechia";
        company.Email = "faktury@priklad.example";
        company.Phone = "+420 222 333 444";
        company.Czech = new CompanyCzech { Ico = SellerIco, RegisterEntry = RegisterEntry, BankAccount = Account };
        if (vatPayer)
            company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-CZ", Country = "CZ", AgencyId = CzechIds.VatAgencyId, IsHome = true, Number = SellerDic });
        data.Settings.Localization.Currency = "CZK";

        data.Customers.Add(new Customer
        {
            Id = "CUS-1",
            Name = "Jan Novák",
            CompanyName = "Odběratel a.s.",
            Email = "ucetni@odberatel.example",
            Phone = "+420 777 888 999",
            TaxNumber = BuyerDic,
            Address = new Address { Street = "Masarykova 12", City = "Brno", ZipCode = "602 00", Country = "Czechia" },
            EInvoicing = new CustomerEInvoiceDetails { LegalId = BuyerIco }
        });
        return data;
    }

    /// <summary>Two hours of consulting at 1,000 a hour at 21 % and a book at 500 at 12 %, or both outside VAT for a business that is not a payer.</summary>
    public static Invoice Invoice(CompanyData data, string currency = "CZK", string number = "#2027-0042")
    {
        var payer = CzechIds.IsVatPayer(data);
        var invoice = new Invoice
        {
            Id = "INV-42",
            InvoiceNumber = number,
            CustomerId = "CUS-1",
            IssueDate = IssueDay,
            DueDate = IssueDay.AddDays(14),
            OriginalCurrency = currency,
            Notes = "Děkujeme za objednávku.",
            LineItems =
            [
                new LineItem { Description = "Konzultace", Quantity = 2, UnitPrice = 1000m, Unit = "hr", TaxCodeId = payer ? "CZ:standard" : null },
                new LineItem { Description = "Kniha", Quantity = 1, UnitPrice = 500m, TaxCodeId = payer ? "CZ:reduced" : null }
            ]
        };
        invoice.Subtotal = 2500m;
        invoice.Total = payer ? 2980m : 2500m;
        invoice.Balance = invoice.Total;
        data.Invoices.Add(invoice);
        return invoice;
    }

    public static XElement Root(IsdocResult result) => XDocument.Load(new MemoryStream(result.Content!)).Root!;

    public static XName N(string localName) => XName.Get(localName, IsdocWriter.Namespace);

    public static decimal Amount(XElement? element) => decimal.Parse(element!.Value, CultureInfo.InvariantCulture);
}

/// <summary>The official ISDOC 6.0.2 invoice schema, for checking a written file against it.</summary>
internal static class IsdocSchema
{
    private static readonly Lazy<XmlSchemaSet> Set = new(() =>
    {
        var set = new XmlSchemaSet { XmlResolver = null };
        using var reader = XmlReader.Create(EInvoiceTestData.Fixture("Schemas", "Isdoc", "isdoc-invoice-6.0.2.xsd"),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        set.Add(null, reader);
        set.Compile();
        return set;
    });

    private static readonly Lock Gate = new();

    public static List<string> Errors(byte[] xml)
    {
        var errors = new List<string>();
        var document = XDocument.Load(new MemoryStream(xml), LoadOptions.SetLineInfo);
        lock (Gate)
            document.Validate(Set.Value, (sender, e) =>
            {
                if (e.Severity == XmlSeverityType.Error)
                    errors.Add(sender is IXmlLineInfo line && line.HasLineInfo() ? $"line {line.LineNumber}: {e.Message}" : e.Message);
            });
        return errors;
    }
}

/// <summary>The ISDOC 6.0.2 Schematron rules (section 4.1) and the sums of A.6, A.10 and A.11 in C#, since the Schematron needs an XSLT 2 processor .NET lacks.</summary>
internal static class IsdocRules
{
    private static readonly XNamespace I = IsdocWriter.Namespace;

    // Every amount the Schematron asks a foreign-currency document to carry a Curr twin for.
    private static readonly string[] Twinned =
    [
        "LineExtensionAmount", "LineExtensionAmountTaxInclusive", "DepositAmount", "TaxableDepositAmount", "TaxInclusiveDepositAmount",
        "TaxAmount", "TaxableAmount", "TaxInclusiveAmount", "AlreadyClaimedTaxableAmount", "AlreadyClaimedTaxAmount",
        "AlreadyClaimedTaxInclusiveAmount", "DifferenceTaxableAmount", "DifferenceTaxAmount", "DifferenceTaxInclusiveAmount",
        "TaxExclusiveAmount", "AlreadyClaimedTaxExclusiveAmount", "DifferenceTaxExclusiveAmount", "PayableRoundingAmount",
        "PaidDepositsAmount", "PayableAmount"
    ];

    public static List<string> Violations(byte[] xml)
    {
        var root = XDocument.Load(new MemoryStream(xml)).Root!;
        var errors = new List<string>();

        var type = int.Parse(root.Element(I + "DocumentType")!.Value, CultureInfo.InvariantCulture);
        if (type is 2 or 3 or 6 && root.Element(I + "OriginalDocumentReferences")?.Elements().Any() != true)
            errors.Add("4.1.1: a corrective document names no original");

        var foreign = root.Element(I + "ForeignCurrencyCode");
        if (foreign != null)
        {
            foreach (var name in Twinned)
            foreach (var parent in root.Descendants().Where(e => e.Element(I + name) != null))
                if (parent.Element(I + name + "Curr") == null)
                    errors.Add($"4.1.2: {parent.Name.LocalName}/{name} has no {name}Curr");
            if (foreign.Value == root.Element(I + "LocalCurrencyCode")!.Value)
                errors.Add("4.1.4: the foreign currency is the local one");
        }
        else
        {
            if (Number(root.Element(I + "CurrRate")) != 1m || Number(root.Element(I + "RefCurrRate")) != 1m)
                errors.Add("4.1.3: CurrRate and RefCurrRate must be 1");
            foreach (var name in Twinned)
                if (root.Descendants(I + name + "Curr").Any())
                    errors.Add($"4.1.3: {name}Curr in a local-currency document");
        }

        if (root.Element(I + "VATApplicable")!.Value == "false"
            && root.Elements(I + "InvoiceLines").Elements(I + "InvoiceLine").Elements(I + "ClassifiedTaxCategory").Elements(I + "VATApplicable").Any(v => v.Value != "false"))
            errors.Add("4.1.5: a document outside VAT has a line subject to VAT");

        foreach (var line in root.Elements(I + "InvoiceLines").Elements(I + "InvoiceLine"))
        {
            var batches = line.Element(I + "Item")?.Element(I + "StoreBatches")?.Elements(I + "StoreBatch").Select(b => b.Element(I + "Quantity")!).ToList();
            if (batches is { Count: > 0 })
            {
                var units = batches.Select(q => q.Attribute("unitCode")?.Value).Distinct().ToList();
                var lineUnit = line.Element(I + "InvoicedQuantity")?.Attribute("unitCode")?.Value;
                if (units.Count > 1 || lineUnit != null && units.Any(u => u != lineUnit))
                    errors.Add("4.1.6: batch units differ");
                if (batches.Sum(Number) != Number(line.Element(I + "InvoicedQuantity")))
                    errors.Add("4.1.7: batch quantities do not add up");
            }

            var item = line.Element(I + "Item");
            if (item?.Element(I + "SecondarySellersItemIdentification") != null && item.Element(I + "SellersItemIdentification") == null)
                errors.Add("4.1.8: secondary item id without a primary");
            if (item?.Element(I + "TertiarySellersItemIdentification") != null
                && (item.Element(I + "SellersItemIdentification") == null || item.Element(I + "SecondarySellersItemIdentification") == null))
                errors.Add("4.1.9: tertiary item id without primary and secondary");
        }

        if (Guid.TryParse(root.Element(I + "UUID")?.Value, out var uuid) && uuid == Guid.Empty)
            errors.Add("A.4: the UUID is empty");

        foreach (var suffix in foreign != null ? new[] { "", "Curr" } : new[] { "" })
            Sums(root, suffix, errors);
        return errors;
    }

    private static void Sums(XElement root, string suffix, List<string> errors)
    {
        decimal V(XElement? parent, string name) => Number(parent?.Element(I + name + suffix));
        var tax = root.Element(I + "TaxTotal")!;
        var rows = tax.Elements(I + "TaxSubTotal").ToList();
        foreach (var row in rows)
        {
            if (V(row, "TaxableAmount") + V(row, "TaxAmount") != V(row, "TaxInclusiveAmount"))
                errors.Add($"A.10{suffix}: taxable and tax do not make the total");
            if (V(row, "AlreadyClaimedTaxableAmount") + V(row, "AlreadyClaimedTaxAmount") != V(row, "AlreadyClaimedTaxInclusiveAmount"))
                errors.Add($"A.10{suffix}: already claimed amounts do not add up");
            if (V(row, "DifferenceTaxableAmount") + V(row, "DifferenceTaxAmount") != V(row, "DifferenceTaxInclusiveAmount"))
                errors.Add($"A.10{suffix}: difference amounts do not add up");
        }

        if (V(tax, "TaxAmount") != rows.Sum(r => V(r, "TaxAmount")))
            errors.Add($"A.10{suffix}: TaxTotal is not the sum of its rows");

        var totals = root.Element(I + "LegalMonetaryTotal")!;
        foreach (var (total, row) in new[]
                 {
                     ("TaxExclusiveAmount", "TaxableAmount"), ("TaxInclusiveAmount", "TaxInclusiveAmount"),
                     ("AlreadyClaimedTaxExclusiveAmount", "AlreadyClaimedTaxableAmount"), ("AlreadyClaimedTaxInclusiveAmount", "AlreadyClaimedTaxInclusiveAmount"),
                     ("DifferenceTaxExclusiveAmount", "DifferenceTaxableAmount"), ("DifferenceTaxInclusiveAmount", "DifferenceTaxInclusiveAmount")
                 })
        {
            if (V(totals, total) != rows.Sum(r => V(r, row)))
                errors.Add($"A.11{suffix}: {total} is not the sum of {row}");
        }

        if (V(totals, "TaxInclusiveAmount") - V(totals, "AlreadyClaimedTaxInclusiveAmount") != V(totals, "DifferenceTaxInclusiveAmount"))
            errors.Add($"A.6{suffix}: the difference is not the total less what was claimed");
        if (V(totals, "DifferenceTaxInclusiveAmount") + V(totals, "PayableRoundingAmount") - V(totals, "PaidDepositsAmount") != V(totals, "PayableAmount"))
            errors.Add($"A.6{suffix}: the amount to pay does not follow from the total");
    }

    private static decimal Number(XElement? element) =>
        element == null ? 0m : decimal.Parse(element.Value, NumberStyles.Number, CultureInfo.InvariantCulture);
}
