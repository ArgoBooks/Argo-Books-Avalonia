using System.Globalization;
using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Slovak;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Czech;

/// <summary>An ISDOC invoice file and the UUID it carries, or why it could not be written.</summary>
public sealed record IsdocResult(byte[]? Content, Guid Uuid, string? Problem);

/// <summary>Writes an invoice as an ISDOC 6.0.2 file, the Czech format accounting software imports, from the same figures the e-invoices use.</summary>
public static class IsdocWriter
{
    public const string Namespace = "http://isdoc.cz/namespace/2013";
    public const string Version = "6.0.2";
    public const string Crowns = "CZK";

    public const string RateMissingMessage =
        "The ISDOC file needs the exchange rate to Czech crowns, which Argo Books has not fetched yet. Connect to the internet and try again.";

    public const string OriginalMissingMessage = "A credit or debit note needs the invoice it corrects before it can be written as ISDOC.";

    public const string NoLinesMessage = "Add a line to the invoice before it can be written as ISDOC.";

    private static readonly XNamespace Ns = Namespace;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    // The namespace of the name-based UUIDs, fixed so the same invoice always carries the same UUID and a reader treats a second copy as the same document (ISDOC 6.0.2, A.4).
    private static readonly Guid UuidSpace = new("8f3c595c-57c4-4730-bff3-844d0f0e665a");

    public static IsdocResult Write(CompanyData data, Invoice invoice, EInvoiceBuildOptions? options = null)
    {
        options ??= new EInvoiceBuildOptions();
        var document = EInvoiceBuilder.FromInvoice(data, invoice, options);
        var type = DocumentType(document);
        var uuid = Uuid(data, type, document.Number);
        if (document.Lines.Count == 0)
            return new IsdocResult(null, uuid, NoLinesMessage);
        if (type is 2 or 3 && document.PrecedingInvoices.Count == 0)
            return new IsdocResult(null, uuid, OriginalMissingMessage);

        var foreign = !string.Equals(document.Currency, Crowns, StringComparison.OrdinalIgnoreCase);
        var rate = foreign ? RateToCrowns(data, invoice, document, options) : 1m;
        if (rate is not > 0)
            return new IsdocResult(null, uuid, RateMissingMessage);

        var writer = new Writer(data, invoice, document, foreign, rate.Value, CzechIds.IsVatPayer(data), options.Rules ?? SalesTaxRulesService.Shared);
        return new IsdocResult(EInvoiceXml.Save(new XDocument(new XDeclaration("1.0", "utf-8", null), writer.Root(type, uuid))), uuid, null);
    }

    /// <summary>The ISDOC UUID of a company's document: the same for every copy of it, different for every other document.</summary>
    public static Guid Uuid(CompanyData data, int documentType, string number)
    {
        var seller = CzechIds.CleanIco(data.Settings.Company.Czech?.Ico) is { Length: 8 } ico ? ico
            : !string.IsNullOrWhiteSpace(data.Settings.CompanyId) ? data.Settings.CompanyId.Trim()
            : data.Settings.Company.Name.Trim();
        return SlovakIds.Version5(UuidSpace, $"ISDOC {seller} {documentType} {number.Trim()}");
    }

    /// <summary>The ISDOC document type: 1 invoice, 2 credit note, 3 debit note, 4 advance invoice that is not a tax document.</summary>
    public static int DocumentType(EInvoiceDocument document) => document.TypeCode switch
    {
        EInvoiceTypeCodes.CreditNote => 2,
        EInvoiceTypeCodes.DebitNote => 3,
        EInvoiceTypeCodes.Prepayment => 4,
        _ => 1
    };

    /// <summary>Fetches the rate to crowns an invoice in another currency needs, so the next write has it; does nothing offline.</summary>
    public static async Task WarmRateAsync(CompanyData data, Invoice invoice)
    {
        var currency = string.IsNullOrWhiteSpace(invoice.OriginalCurrency) ? Crowns : invoice.OriginalCurrency.Trim().ToUpperInvariant();
        if (currency == Crowns)
            return;
        await InvoiceParticulars.WarmHomeCurrencyRateAsync(invoice, data);
        try
        {
            if (ExchangeRateService.Instance is { } service)
                await service.GetExchangeRateAsync(currency, Crowns, InvoiceParticulars.TaxPoint(invoice));
        }
        catch (Exception)
        {
            // Offline the rate stays missing, and the write says so.
        }
    }

    // A VAT payer converts at the rate its invoice states the VAT in crowns with, a business outside VAT at the rate for the day of the sale.
    private static decimal? RateToCrowns(CompanyData data, Invoice invoice, EInvoiceDocument document, EInvoiceBuildOptions options)
    {
        if (string.Equals(document.TaxCurrency, Crowns, StringComparison.OrdinalIgnoreCase) && document.TaxCurrencyRate is > 0 and var taxRate)
            return taxRate;
        var need = InvoiceParticulars.HomeCurrencyRateFor(invoice, data, options.Rules)
                   ?? new HomeCurrencyRate(document.Currency.ToUpperInvariant(), Crowns, InvoiceParticulars.TaxPoint(invoice), CzechIds.VatAgencyId);
        return options.TaxCurrencyRate != null ? options.TaxCurrencyRate(need) : InvoiceParticulars.ConversionRate(need)?.Rate;
    }

    /// <summary>The street and the house number of an address line, such as Vinohradská and 1234/56, which ISDOC keeps apart.</summary>
    public static (string Street, string Number) SplitStreet(string? line)
    {
        var text = string.Join(", ", (line ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var space = text.LastIndexOf(' ');
        return space > 0 && space < text.Length - 1 && char.IsDigit(text[space + 1])
            ? (text[..space].TrimEnd(',', ' '), text[(space + 1)..])
            : (text, string.Empty);
    }

    private sealed class Writer(CompanyData data, Invoice invoice, EInvoiceDocument document, bool foreign, decimal rate, bool payer, SalesTaxRulesService rules)
    {
        private readonly TaxCodeCatalog _catalog = new(data, rules);
        private readonly DateTime _taxPoint = InvoiceParticulars.TaxPoint(invoice);

        public XElement Root(int type, Guid uuid)
        {
            var notes = string.Join("\n", document.Notes.Select(n => n.Text.Trim()).Where(n => n.Length > 0));
            var lines = Lines().ToList();
            var rows = document.VatBreakdown.Select(Row).ToList();
            var tax = (Foreign: rows.Sum(r => r.Tax), Local: rows.Sum(r => r.LocalTax));
            var exclusive = (Foreign: rows.Sum(r => r.Taxable), Local: rows.Sum(r => r.LocalTaxable));
            var inclusive = (Foreign: exclusive.Foreign + tax.Foreign, Local: exclusive.Local + tax.Local);
            var rounding = (Foreign: document.Totals.Rounding, Local: Local(document.Totals.Rounding));
            var payable = (Foreign: inclusive.Foreign + rounding.Foreign, Local: inclusive.Local + rounding.Local);

            return new XElement(Ns + "Invoice", new XAttribute("version", Version),
                E("DocumentType", type.ToString(Invariant)),
                E("ID", document.Number),
                E("UUID", uuid.ToString("D").ToUpperInvariant()),
                E("IssuingSystem", "Argo Books " + AppInfo.VersionNumber),
                E("IssueDate", EInvoiceXml.Date(document.IssueDate)),
                payer && type is 1 ? E("TaxPointDate", EInvoiceXml.Date(DateOnly.FromDateTime(_taxPoint))) : null,
                E("VATApplicable", Bool(payer)),
                E("ElectronicPossibilityAgreementReference", string.Empty),
                Text("Note", notes),
                E("LocalCurrencyCode", Crowns),
                foreign ? E("ForeignCurrencyCode", document.Currency.ToUpperInvariant()) : null,
                E("CurrRate", rate.ToString("0.######", Invariant)),
                E("RefCurrRate", "1"),
                new XElement(Ns + "AccountingSupplierParty", SupplierParty()),
                new XElement(Ns + "AccountingCustomerParty", CustomerParty()),
                OrderReferences(),
                OriginalDocuments(type),
                new XElement(Ns + "InvoiceLines", lines),
                new XElement(Ns + "TaxTotal",
                    rows.Select(SubTotal),
                    CurrFirst("TaxAmount", tax.Foreign, tax.Local)),
                new XElement(Ns + "LegalMonetaryTotal",
                    CurrAfter("TaxExclusiveAmount", exclusive.Foreign, exclusive.Local),
                    CurrAfter("TaxInclusiveAmount", inclusive.Foreign, inclusive.Local),
                    CurrAfter("AlreadyClaimedTaxExclusiveAmount", 0m, 0m),
                    CurrAfter("AlreadyClaimedTaxInclusiveAmount", 0m, 0m),
                    CurrAfter("DifferenceTaxExclusiveAmount", exclusive.Foreign, exclusive.Local),
                    CurrAfter("DifferenceTaxInclusiveAmount", inclusive.Foreign, inclusive.Local),
                    rounding.Foreign != 0 ? CurrAfter("PayableRoundingAmount", rounding.Foreign, rounding.Local) : null,
                    CurrAfter("PaidDepositsAmount", 0m, 0m),
                    CurrAfter("PayableAmount", payable.Foreign, payable.Local)),
                PaymentMeans(payable.Foreign, payable.Local));
        }

        private XElement SupplierParty()
        {
            var company = data.Settings.Company;
            var czech = company.Czech;
            return Party(null, CzechIds.CleanIco(czech?.Ico), company.Name.Trim(), document.Seller.Address, document.Seller.VatId,
                string.IsNullOrWhiteSpace(czech?.RegisterEntry) ? null : czech.RegisterEntry.Trim(), null,
                document.Seller.Contact?.Phone, document.Seller.Contact?.Email);
        }

        private XElement CustomerParty()
        {
            var customer = data.Customers.FirstOrDefault(c => c.Id == invoice.CustomerId);
            var legal = customer?.EInvoicing?.LegalId?.Trim();
            var id = string.IsNullOrEmpty(legal) ? string.Empty
                : document.Buyer.Address.CountryCode == "CZ" && CzechIds.IsIco(legal) ? CzechIds.CleanIco(legal)
                : legal;
            var buyer = document.Buyer;
            return Party(customer?.Id, id, buyer.Name, buyer.Address, buyer.VatId, null, buyer.Contact?.Name, buyer.Contact?.Phone, buyer.Contact?.Email);
        }

        private static XElement Party(string? userId, string id, string name, EInvoiceAddress address, string? vatId, string? register,
            string? contactName, string? phone, string? email)
        {
            var (street, number) = SplitStreet(address.Line1);
            var country = string.IsNullOrWhiteSpace(address.CountryCode) ? "CZ" : address.CountryCode;
            return new XElement(Ns + "Party",
                new XElement(Ns + "PartyIdentification", Text("UserID", userId), E("ID", id)),
                new XElement(Ns + "PartyName", E("Name", name)),
                new XElement(Ns + "PostalAddress",
                    E("StreetName", street),
                    E("BuildingNumber", number),
                    E("CityName", address.City ?? string.Empty),
                    E("PostalZone", address.PostCode ?? string.Empty),
                    new XElement(Ns + "Country", E("IdentificationCode", country), E("Name", Countries.Find(country)?.Name ?? country))),
                string.IsNullOrWhiteSpace(vatId) ? null : new XElement(Ns + "PartyTaxScheme", E("CompanyID", vatId), E("TaxScheme", "VAT")),
                register == null ? null : new XElement(Ns + "RegisterIdentification", E("Preformatted", register)),
                Group("Contact", Text("Name", contactName), Text("Telephone", phone), Text("ElectronicMail", email)));
        }

        private XElement? OrderReferences() =>
            string.IsNullOrWhiteSpace(document.OrderReference) ? null
                : new XElement(Ns + "OrderReferences", new XElement(Ns + "OrderReference",
                    E("SalesOrderID", document.OrderReference.Trim()), E("ExternalOrderID", document.OrderReference.Trim())));

        private XElement? OriginalDocuments(int type) =>
            type is not (2 or 3) ? null
                : new XElement(Ns + "OriginalDocumentReferences", document.PrecedingInvoices.Select(p => new XElement(Ns + "OriginalDocumentReference",
                    E("ID", p.Number),
                    p.IssueDate is { } date ? E("IssueDate", EInvoiceXml.Date(date)) : null,
                    E("UUID", Uuid(data, 1, p.Number).ToString("D").ToUpperInvariant()))));

        private IEnumerable<XElement> Lines()
        {
            var gross = invoice.PricesIncludeTax;
            for (var i = 0; i < document.Lines.Count; i++)
            {
                var line = document.Lines[i];
                var item = i < invoice.LineItems.Count ? invoice.LineItems[i] : null;
                var applicable = Applies(line.VatCategory);
                var percent = applicable ? line.VatRate ?? 0m : 0m;
                var baseQuantity = line.BaseQuantity is { } b and not 0 ? b : 1m;
                decimal? before = line.AllowancesCharges.Count > 0 ? EInvoiceCalculator.Round(line.Quantity * line.NetPrice / baseQuantity) : null;
                var unitGross = gross && item != null && applicable ? Math.Max(0m, item.UnitPrice) : line.NetPrice * (1m + percent / 100m);
                var note = _catalog.Resolve(line.TaxCodeId, _taxPoint)?.InvoiceNote;
                yield return Line(line.Id, line.Quantity, line.UnitCode, line.NetAmount, before, line.NetPrice, unitGross, percent, applicable, note,
                    line.Name, line.SellerItemId);
            }

            var next = document.Lines.Count;
            foreach (var amount in document.AllowancesCharges)
            {
                next++;
                var applicable = Applies(amount.VatCategory ?? EInvoiceVatCategories.Standard);
                var percent = applicable ? amount.VatRate ?? 0m : 0m;
                var net = amount.IsCharge ? amount.Amount : -amount.Amount;
                yield return Line(next.ToString(Invariant), 1m, null, net, null, net, net * (1m + percent / 100m), percent, applicable, null, Name(amount), null);
            }
        }

        private XElement Line(string id, decimal quantity, string? unitCode, decimal net, decimal? before, decimal unitNet, decimal unitGross,
            decimal percent, bool applicable, string? vatNote, string? description, string? sku)
        {
            var tax = applicable ? EInvoiceCalculator.VatOn(net, percent) : 0m;
            return new XElement(Ns + "InvoiceLine",
                E("ID", id),
                new XElement(Ns + "InvoicedQuantity", string.IsNullOrWhiteSpace(unitCode) ? null : new XAttribute("unitCode", unitCode), EInvoiceXml.Quantity(quantity)),
                CurrFirst("LineExtensionAmount", net, Local(net)),
                before is { } b ? E("LineExtensionAmountBeforeDiscount", EInvoiceXml.Amount(Local(b))) : null,
                CurrFirst("LineExtensionAmountTaxInclusive", net + tax, Local(net + tax)),
                before is { } c ? E("LineExtensionAmountTaxInclusiveBeforeDiscount", EInvoiceXml.Amount(Local(c + (applicable ? EInvoiceCalculator.VatOn(c, percent) : 0m)))) : null,
                E("LineExtensionTaxAmount", EInvoiceXml.Amount(Local(net + tax) - Local(net))),
                E("UnitPrice", EInvoiceXml.Price(unitNet * rate)),
                E("UnitPriceTaxInclusive", EInvoiceXml.Price(unitGross * rate)),
                Category("ClassifiedTaxCategory", percent, applicable, method: true),
                Text("VATNote", vatNote),
                Group("Item", Text("Description", description), Group("SellersItemIdentification", Text("ID", sku))));
        }

        private (EInvoiceVatBreakdown Row, bool Applicable, decimal Taxable, decimal Tax, decimal LocalTaxable, decimal LocalTax) Row(EInvoiceVatBreakdown row)
        {
            var applicable = Applies(row.Category);
            var tax = applicable ? row.TaxAmount : 0m;
            return (row, applicable, row.TaxableAmount, tax, Local(row.TaxableAmount), Local(tax));
        }

        private XElement SubTotal((EInvoiceVatBreakdown Row, bool Applicable, decimal Taxable, decimal Tax, decimal LocalTaxable, decimal LocalTax) r) =>
            new(Ns + "TaxSubTotal",
                CurrFirst("TaxableAmount", r.Taxable, r.LocalTaxable),
                CurrFirst("TaxAmount", r.Tax, r.LocalTax),
                CurrFirst("TaxInclusiveAmount", r.Taxable + r.Tax, r.LocalTaxable + r.LocalTax),
                CurrFirst("AlreadyClaimedTaxableAmount", 0m, 0m),
                CurrFirst("AlreadyClaimedTaxAmount", 0m, 0m),
                CurrFirst("AlreadyClaimedTaxInclusiveAmount", 0m, 0m),
                CurrFirst("DifferenceTaxableAmount", r.Taxable, r.LocalTaxable),
                CurrFirst("DifferenceTaxAmount", r.Tax, r.LocalTax),
                CurrFirst("DifferenceTaxInclusiveAmount", r.Taxable + r.Tax, r.LocalTaxable + r.LocalTax),
                Category("TaxCategory", r.Applicable ? r.Row.Rate : 0m, r.Applicable, method: false));

        private XElement Category(string name, decimal percent, bool applicable, bool method) =>
            new(Ns + name,
                E("Percent", EInvoiceXml.Percent(percent)),
                method ? E("VATCalculationMethod", invoice.PricesIncludeTax ? "1" : "0") : null,
                !method && applicable ? E("TaxScheme", "VAT") : null,
                E("VATApplicable", Bool(applicable)));

        private XElement? PaymentMeans(decimal payableForeign, decimal payableLocal)
        {
            if (CzechBankAccounts.Parse(data.Settings.Company.Czech?.BankAccount) is not { } account)
                return null;
            var paid = Math.Max(0m, invoice.NetPaid);
            var due = foreign ? Local(Math.Max(0m, payableForeign - paid)) : Math.Max(0m, payableLocal - paid);
            if (due <= 0)
                return null;

            var number = (account.Prefix.TrimStart('0') is { Length: > 0 } prefix ? prefix + "-" : "") + account.Number.TrimStart('0');
            return new XElement(Ns + "PaymentMeans", new XElement(Ns + "Payment",
                E("PaidAmount", EInvoiceXml.Amount(due)),
                E("PaymentMeansCode", "42"),
                new XElement(Ns + "Details",
                    E("PaymentDueDate", EInvoiceXml.Date(document.DueDate ?? document.IssueDate)),
                    E("ID", number),
                    E("BankCode", account.BankCode),
                    E("Name", IsdocBanks.Name(account.BankCode) ?? CzechBankAccounts.BankName(account.BankCode) ?? string.Empty),
                    E("IBAN", CzechBankAccounts.Iban(account)),
                    E("BIC", IsdocBanks.Bic(account.BankCode) ?? string.Empty),
                    Text("VariableSymbol", QrPlatba.VariableSymbol(invoice.InvoiceNumber)))));
        }

        // A business outside VAT charges none on any line, and neither does a sale outside its scope (ISDOC 6.0.2, 4.1.5).
        private bool Applies(string category) => payer && category != EInvoiceVatCategories.OutOfScope;

        private decimal Local(decimal amount) => foreign ? EInvoiceCalculator.Round(amount * rate) : amount;

        // The line amounts and the tax recap put the foreign-currency twin before the amount in crowns, the totals after it.
        private IEnumerable<XElement> CurrFirst(string name, decimal inForeign, decimal inCrowns)
        {
            if (foreign)
                yield return E(name + "Curr", EInvoiceXml.Amount(inForeign));
            yield return E(name, EInvoiceXml.Amount(inCrowns));
        }

        private IEnumerable<XElement> CurrAfter(string name, decimal inForeign, decimal inCrowns)
        {
            yield return E(name, EInvoiceXml.Amount(inCrowns));
            if (foreign)
                yield return E(name + "Curr", EInvoiceXml.Amount(inForeign));
        }

        private static string Name(EInvoiceAllowanceCharge amount) => amount.ReasonCode switch
        {
            "95" => "Sleva",
            "FC" => "Doprava",
            _ => amount.Reason is null or "Fee" ? "Poplatek" : amount.Reason
        };
    }

    private static XElement E(string name, string value) => new(Ns + name, value);

    private static XElement? Text(string name, string? value) => EInvoiceXml.Text(Ns + name, value);

    private static XElement? Group(string name, params object?[] children) => EInvoiceXml.Group(Ns + name, children);

    private static string Bool(bool value) => value ? "true" : "false";
}
