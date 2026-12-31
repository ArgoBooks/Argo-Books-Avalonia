using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Greek;

/// <summary>AADE's myDATA namespaces, from the v2.0.2 XSDs; "Classificaton" is spelt as AADE spells it.</summary>
public static class MyDataNames
{
    public static readonly XNamespace Invoice = "http://www.aade.gr/myDATA/invoice/v1.0";
    public static readonly XNamespace Income = "https://www.aade.gr/myDATA/incomeClassificaton/v1.0";
    public static readonly XNamespace Expenses = "https://www.aade.gr/myDATA/expensesClassificaton/v1.0";
}

/// <summary>Writes the myDATA documents Argo sends or saves: InvoicesDoc, IncomeClassificationsDoc and ExpensesClassificationsDoc.</summary>
public static class MyDataWriter
{
    private static XNamespace Inv => MyDataNames.Invoice;
    private static XNamespace Icls => MyDataNames.Income;
    private static XNamespace Ecls => MyDataNames.Expenses;

    /// <summary>The invoice as an InvoicesDoc, for a business that saves files instead of sending through Invopop.</summary>
    public static XDocument InvoicesDoc(EInvoiceDocument document, GreekInvoice greek)
    {
        var seller = GreekTaxNumber.Clean(document.Seller.VatId) ?? GreekTaxNumber.Clean(document.Seller.TaxRegistrationId) ?? string.Empty;
        var invoice = new XElement(Inv + "invoice",
            new XElement(Inv + "issuer", new XElement(Inv + "vatNumber", seller), new XElement(Inv + "country", "GR"), new XElement(Inv + "branch", greek.Branch)));
        if (GreekCodes.NeedsCounterpart(greek.InvoiceType))
            invoice.Add(Counterpart(document.Buyer));

        var header = new XElement(Inv + "invoiceHeader",
            new XElement(Inv + "series", greek.Series),
            new XElement(Inv + "aa", greek.Aa),
            new XElement(Inv + "issueDate", document.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(Inv + "invoiceType", greek.InvoiceType));
        if (document.Currency != "EUR")
        {
            header.Add(new XElement(Inv + "currency", document.Currency));
            if (document.TaxCurrency == "EUR" && document.TaxCurrencyRate is { } rate)
                header.Add(new XElement(Inv + "exchangeRate", rate.ToString("0.#####", CultureInfo.InvariantCulture)));
        }
        if (greek.CorrelatedMark is { } mark)
            header.Add(new XElement(Inv + "correlatedInvoices", mark));
        invoice.Add(header);

        invoice.Add(new XElement(Inv + "paymentMethods",
            new XElement(Inv + "paymentMethodDetails", new XElement(Inv + "type", greek.PaymentType), new XElement(Inv + "amount", Amount(greek.TotalGross)))));

        foreach (var line in greek.Lines)
        {
            var row = new XElement(Inv + "invoiceDetails",
                new XElement(Inv + "lineNumber", line.Number),
                new XElement(Inv + "quantity", line.Quantity.ToString("0.##", CultureInfo.InvariantCulture)),
                new XElement(Inv + "measurementUnit", GreekCodes.MeasurementUnit(line.UnitCode)),
                new XElement(Inv + "netValue", Amount(line.Net)),
                new XElement(Inv + "vatCategory", line.VatCategory),
                new XElement(Inv + "vatAmount", Amount(line.Vat)));
            if (line.Exemption is { } exemption)
                row.Add(new XElement(Inv + "vatExemptionCategory", exemption));
            row.Add(new XElement(Inv + "incomeClassification", Classification(line.IncomeType, line.IncomeCategory, line.Net)));
            invoice.Add(row);
        }

        var summary = new XElement(Inv + "invoiceSummary",
            new XElement(Inv + "totalNetValue", Amount(greek.TotalNet)),
            new XElement(Inv + "totalVatAmount", Amount(greek.TotalVat)),
            new XElement(Inv + "totalWithheldAmount", Amount(0)),
            new XElement(Inv + "totalFeesAmount", Amount(0)),
            new XElement(Inv + "totalStampDutyAmount", Amount(0)),
            new XElement(Inv + "totalOtherTaxesAmount", Amount(0)),
            new XElement(Inv + "totalDeductionsAmount", Amount(0)),
            new XElement(Inv + "totalGrossValue", Amount(greek.TotalGross)));
        foreach (var group in greek.Lines.GroupBy(l => (l.IncomeType, l.IncomeCategory)))
            summary.Add(new XElement(Inv + "incomeClassification", Classification(group.Key.IncomeType, group.Key.IncomeCategory, group.Sum(l => l.Net))));
        invoice.Add(summary);

        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement(Inv + "InvoicesDoc", new XAttribute(XNamespace.Xmlns + "icls", Icls), new XAttribute(XNamespace.Xmlns + "ecls", Ecls), invoice));
    }

    /// <summary>The income classification of each line of an invoice that has its MARK.</summary>
    public static XDocument IncomeClassifications(string mark, GreekInvoice greek)
    {
        var classification = new XElement(Icls + "incomeInvoiceClassification", new XElement(Icls + "invoiceMark", mark));
        foreach (var line in greek.Lines)
            classification.Add(new XElement(Icls + "invoicesIncomeClassificationDetails",
                new XElement(Icls + "lineNumber", line.Number),
                new XElement(Icls + "incomeClassificationDetailData",
                    new XElement(Icls + "classificationType", line.IncomeType),
                    new XElement(Icls + "classificationCategory", line.IncomeCategory),
                    new XElement(Icls + "amount", Amount(line.Net)))));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), new XElement(Icls + "IncomeClassificationsDoc", classification));
    }

    /// <summary>The expense classification of a received invoice: an E3 line and a VAT line for each of its rows.</summary>
    public static XDocument ExpensesClassifications(string mark, IReadOnlyList<MyDataRow> rows, string category, string type)
    {
        var classification = new XElement(Ecls + "expensesInvoiceClassification", new XElement(Ecls + "invoiceMark", mark));
        foreach (var row in rows)
        {
            var vat = new XElement(Ecls + "expensesClassificationDetailData",
                new XElement(Ecls + "classificationType", GreekCodes.ExpenseVatType(category)),
                new XElement(Ecls + "amount", Amount(row.Net)),
                new XElement(Ecls + "vatAmount", Amount(row.Vat)),
                new XElement(Ecls + "vatCategory", row.VatCategory));
            if (row.Exemption is { } exemption)
                vat.Add(new XElement(Ecls + "vatExemptionCategory", exemption));
            classification.Add(new XElement(Ecls + "invoicesExpensesClassificationDetails",
                new XElement(Ecls + "lineNumber", row.LineNumber),
                new XElement(Ecls + "expensesClassificationDetailData",
                    new XElement(Ecls + "classificationType", type),
                    new XElement(Ecls + "classificationCategory", category),
                    new XElement(Ecls + "amount", Amount(row.Net))),
                vat));
        }
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), new XElement(Ecls + "ExpensesClassificationsDoc", classification));
    }

    /// <summary>Refuses a received invoice: transactionMode 1, which myDATA records against the supplier's MARK.</summary>
    public static XDocument Reject(string mark) => new(new XDeclaration("1.0", "UTF-8", null),
        new XElement(Ecls + "ExpensesClassificationsDoc",
            new XElement(Ecls + "expensesInvoiceClassification", new XElement(Ecls + "invoiceMark", mark), new XElement(Ecls + "transactionMode", 1))));

    public static byte[] Bytes(XDocument document)
    {
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            document.Save(writer);
        return stream.ToArray();
    }

    private static XElement Counterpart(EInvoiceParty buyer)
    {
        var country = string.IsNullOrEmpty(buyer.Address.CountryCode) ? "GR" : buyer.Address.CountryCode.ToUpperInvariant();
        var party = new XElement(Inv + "counterpart",
            new XElement(Inv + "vatNumber", GoblWriter.TaxCode(buyer, country) ?? string.Empty),
            new XElement(Inv + "country", country),
            new XElement(Inv + "branch", 0));
        // AADE takes a Greek counterpart's name from its registry and refuses one sent with the invoice.
        if (country != "GR")
            party.Add(new XElement(Inv + "name", buyer.Name));
        if (!string.IsNullOrWhiteSpace(buyer.Address.PostCode) && !string.IsNullOrWhiteSpace(buyer.Address.City))
        {
            var address = new XElement(Inv + "address");
            if (!string.IsNullOrWhiteSpace(buyer.Address.Line1))
                address.Add(new XElement(Inv + "street", buyer.Address.Line1));
            address.Add(new XElement(Inv + "postalCode", buyer.Address.PostCode), new XElement(Inv + "city", buyer.Address.City));
            party.Add(address);
        }
        return party;
    }

    private static object[] Classification(string type, string category, decimal amount) =>
    [
        new XElement(Icls + "classificationType", type),
        new XElement(Icls + "classificationCategory", category),
        new XElement(Icls + "amount", Amount(amount))
    ];

    internal static string Amount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>One row of a myDATA invoice, as an expense classification needs it.</summary>
public sealed record MyDataRow(int LineNumber, decimal Net, decimal Vat, int VatCategory, int? Exemption);

/// <summary>One answer in a myDATA ResponseDoc.</summary>
public sealed class MyDataResponse
{
    public string StatusCode { get; init; } = string.Empty;
    public string? Uid { get; init; }
    public string? Mark { get; init; }
    public string? ClassificationMark { get; init; }
    public string? AuthenticationCode { get; init; }
    public string? QrUrl { get; init; }
    public List<(string Code, string Message)> Errors { get; init; } = [];
    public bool Ok => StatusCode == "Success";
}

/// <summary>Reads myDATA's InvoicesDoc into the shared model, and its RequestedDoc and ResponseDoc answers.</summary>
public sealed class MyDataReader : IEInvoiceReader
{
    private static XNamespace Inv => MyDataNames.Invoice;

    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.MyData;

    public bool CanRead(byte[] content, string? fileName)
    {
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(content), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            return reader.MoveToContent() == XmlNodeType.Element && reader.LocalName == "InvoicesDoc" && reader.NamespaceURI == Inv.NamespaceName;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    public EInvoiceDocument Read(byte[] content)
    {
        var invoice = Load(content).Root?.Element(Inv + "invoice") ?? throw new FormatException("The InvoicesDoc holds no invoice.");
        var document = Read(invoice);
        document.Source = new EInvoiceSource { Format = EInvoiceSourceFormat.MyData, Original = content };
        return document;
    }

    public static EInvoiceDocument Read(XElement invoice)
    {
        var header = invoice.Element(Inv + "invoiceHeader") ?? throw new FormatException("The invoice has no header.");
        var type = Text(header, "invoiceType") ?? "1.1";
        var series = Text(header, "series") ?? "0";
        var aa = Text(header, "aa") ?? string.Empty;
        var document = new EInvoiceDocument
        {
            Number = series == "0" ? aa : series + "-" + aa,
            IssueDate = DateOnly.TryParse(Text(header, "issueDate"), CultureInfo.InvariantCulture, out var issued) ? issued : default,
            TypeCode = type.StartsWith("5.", StringComparison.Ordinal) || type == "11.4" ? EInvoiceTypeCodes.CreditNote : EInvoiceTypeCodes.Invoice,
            Currency = Text(header, "currency") ?? "EUR",
            Seller = Party(invoice.Element(Inv + "issuer")),
            Buyer = Party(invoice.Element(Inv + "counterpart")),
            Country = new EInvoiceCountryData
            {
                Greece = new EInvoiceGreeceData
                {
                    InvoiceType = type, Series = series, Mark = Text(invoice, "mark"),
                    CorrelatedMark = header.Elements(Inv + "correlatedInvoices").Select(e => e.Value.Trim()).FirstOrDefault(),
                    Branch = int.TryParse(Text(invoice.Element(Inv + "issuer"), "branch"), out var branch) ? branch : 0
                }
            }
        };
        foreach (var mark in header.Elements(Inv + "correlatedInvoices"))
            document.PrecedingInvoices.Add(new EInvoicePrecedingInvoice { Number = mark.Value.Trim(), SystemId = mark.Value.Trim() });

        var vats = new List<decimal>();
        foreach (var row in invoice.Elements(Inv + "invoiceDetails"))
        {
            vats.Add(Decimal(row, "vatAmount"));
            var net = Decimal(row, "netValue");
            var quantity = Decimal(row, "quantity");
            var category = int.TryParse(Text(row, "vatCategory"), out var c) ? c : 7;
            var exemption = int.TryParse(Text(row, "vatExemptionCategory"), out var x) ? x : (int?)null;
            var line = new EInvoiceLine
            {
                Id = Text(row, "lineNumber") ?? (document.Lines.Count + 1).ToString(CultureInfo.InvariantCulture),
                Name = Text(row, "itemDescr") ?? Text(row, "lineComments") ?? "#" + (Text(row, "lineNumber") ?? string.Empty),
                Quantity = quantity == 0 ? 1 : quantity,
                UnitCode = GreekCodes.UnitCode(Text(row, "measurementUnit")),
                NetAmount = net,
                NetPrice = quantity == 0 ? net : Math.Round(net / quantity, 6, MidpointRounding.AwayFromZero),
                VatCategory = EnCategory(category, exemption),
                VatRate = EInvoiceCodeLists.MyDataRate(category) ?? 0m
            };
            document.Lines.Add(line);
        }

        var summary = invoice.Element(Inv + "invoiceSummary");
        var totalNet = Decimal(summary, "totalNetValue");
        var totalVat = Decimal(summary, "totalVatAmount");
        var gross = Decimal(summary, "totalGrossValue");
        // Fees and stamp duty are added to the price outside VAT, so they come in as charges the expense keeps as its fee.
        foreach (var (amount, reason) in new[] { (Decimal(summary, "totalFeesAmount"), "Fees"), (Decimal(summary, "totalStampDutyAmount"), "Stamp duty") })
            if (amount != 0)
                document.AllowancesCharges.Add(new EInvoiceAllowanceCharge { IsCharge = true, Amount = amount, Reason = reason, VatCategory = EInvoiceVatCategories.OutOfScope });
        var charges = document.AllowancesCharges.Sum(c => c.Amount);
        document.Totals = new EInvoiceTotals
        {
            LineNetTotal = document.Lines.Sum(l => l.NetAmount), ChargeTotal = charges, TaxExclusive = totalNet + charges, TaxTotal = totalVat,
            TaxInclusive = totalNet + charges + totalVat, Payable = gross
        };
        foreach (var group in document.Lines.Select((l, i) => (Line: l, Vat: vats[i])).GroupBy(x => (x.Line.VatCategory, x.Line.VatRate)))
            document.VatBreakdown.Add(new EInvoiceVatBreakdown
            {
                Category = group.Key.VatCategory, Rate = group.Key.VatRate ?? 0m, TaxableAmount = group.Sum(x => x.Line.NetAmount), TaxAmount = group.Sum(x => x.Vat)
            });
        return document;
    }

    /// <summary>The invoice type and rows of an InvoicesDoc, or null when the file isn't one.</summary>
    public static (string Type, List<MyDataRow> Rows)? Rows(byte[] content)
    {
        XElement? invoice;
        try
        {
            invoice = Load(content).Root?.Element(Inv + "invoice");
        }
        catch (XmlException)
        {
            return null;
        }
        if (invoice == null)
            return null;
        var rows = invoice.Elements(Inv + "invoiceDetails").Select(r => new MyDataRow(
            int.TryParse(Text(r, "lineNumber"), out var n) ? n : 1, Decimal(r, "netValue"), Decimal(r, "vatAmount"),
            int.TryParse(Text(r, "vatCategory"), out var c) ? c : 7,
            int.TryParse(Text(r, "vatExemptionCategory"), out var x) ? x : null)).ToList();
        return (Text(invoice.Element(Inv + "invoiceHeader"), "invoiceType") ?? "1.1", rows);
    }

    /// <summary>The invoices of a RequestDocs answer, each with its MARK as an InvoicesDoc of its own, and the continuation token when there are more.</summary>
    public static (List<(string? Mark, byte[] File)> Invoices, (string PartitionKey, string RowKey)? Next) Requested(byte[] content)
    {
        var root = Load(content).Root ?? throw new FormatException("The answer is empty.");
        var invoices = root.Element(Inv + "invoicesDoc")?.Elements(Inv + "invoice")
            .Select(i => (Text(i, "mark"), MyDataWriter.Bytes(new XDocument(new XDeclaration("1.0", "UTF-8", null),
                new XElement(Inv + "InvoicesDoc", new XAttribute(XNamespace.Xmlns + "icls", MyDataNames.Income), new XAttribute(XNamespace.Xmlns + "ecls", MyDataNames.Expenses),
                    new XElement(i))))))
            .ToList() ?? [];
        var token = root.Element(Inv + "continuationToken");
        var next = token != null && Text(token, "nextPartitionKey") is { } partition && Text(token, "nextRowKey") is { } row ? (partition, row) : ((string, string)?)null;
        return (invoices, next);
    }

    /// <summary>The answers in a myDATA ResponseDoc, which carries no namespace.</summary>
    public static List<MyDataResponse> Responses(byte[] content) =>
        Load(content).Root?.Elements().Where(e => e.Name.LocalName == "response").Select(r => new MyDataResponse
        {
            StatusCode = Local(r, "statusCode") ?? string.Empty,
            Uid = Local(r, "invoiceUid"),
            Mark = Local(r, "invoiceMark"),
            ClassificationMark = Local(r, "classificationMark"),
            AuthenticationCode = Local(r, "authenticationCode"),
            QrUrl = Local(r, "qrUrl"),
            Errors = r.Elements().Where(e => e.Name.LocalName == "errors").SelectMany(e => e.Elements())
                .Select(e => (Local(e, "code") ?? string.Empty, Local(e, "message") ?? string.Empty)).ToList()
        }).ToList() ?? [];

    internal static XDocument Load(byte[] content)
    {
        using var reader = XmlReader.Create(new MemoryStream(content), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }

    private static EInvoiceParty Party(XElement? party)
    {
        if (party == null)
            return new EInvoiceParty { IsConsumer = true };
        var country = Text(party, "country") ?? "GR";
        var vat = Text(party, "vatNumber");
        var address = party.Element(Inv + "address");
        return new EInvoiceParty
        {
            Name = Text(party, "name") ?? (vat == null ? string.Empty : "ΑΦΜ " + vat),
            VatId = vat == null ? null : (country == "GR" ? "EL" : country) + vat,
            Address = new EInvoiceAddress
            {
                Line1 = string.Join(' ', new[] { Text(address, "street"), Text(address, "number") }.Where(p => p != null)) is { Length: > 0 } street ? street : null,
                PostCode = Text(address, "postalCode"),
                City = Text(address, "city"),
                CountryCode = country
            }
        };
    }

    // A no-VAT line keeps the EN 16931 category its exemption stands for, so the readable view and the expense show the right treatment.
    private static string EnCategory(int category, int? exemption) => category switch
    {
        7 => exemption switch
        {
            14 => EInvoiceVatCategories.IntraCommunity,
            8 or 28 => EInvoiceVatCategories.Export,
            16 => EInvoiceVatCategories.ReverseCharge,
            1 or 2 or 3 or 4 or 24 or 29 or 30 or 31 => EInvoiceVatCategories.OutOfScope,
            _ => EInvoiceVatCategories.Exempt
        },
        8 => EInvoiceVatCategories.OutOfScope,
        _ => EInvoiceVatCategories.Standard
    };

    private static string? Text(XElement? parent, string name) => parent?.Element(Inv + name)?.Value.Trim() is { Length: > 0 } value ? value : null;

    private static string? Local(XElement parent, string name) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() is { Length: > 0 } value ? value : null;

    private static decimal Decimal(XElement? parent, string name) =>
        decimal.TryParse(Text(parent, name), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0m;
}
