using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.CentralBankRates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.InvoiceTemplates;

/// <summary>The exchange an invoice's tax needs to be shown in the seller's own currency: from the invoice's currency to the agency's, at one day's rate.</summary>
public record HomeCurrencyRate(string From, string To, DateTime Date, string AgencyId);

/// <summary>A row of an invoice's tax summary: one rate or exemption, the amount before tax it applies to, and its tax.</summary>
public record TaxSummaryRow(string Label, decimal Net, decimal Tax);

/// <summary>The particulars a country's law asks an invoice to print, worked out from the company's registrations and the rules files.</summary>
public static class InvoiceParticulars
{
    /// <summary>The headings the built-in templates start with, which an owner who has not retyped the heading still has.</summary>
    private static readonly HashSet<string> FactoryHeadings = new(StringComparer.Ordinal) { "INVOICE", "Invoice", "SALES RECEIPT" };

    /// <summary>A customer is a business when it has a company name or a tax number, which in a bloc such as the EU has to be one its country could issue.</summary>
    public static bool IsBusiness(Customer? customer, SalesTaxRulesService? rules = null)
    {
        if (!string.IsNullOrWhiteSpace(customer?.CompanyName))
            return true;
        if (string.IsNullOrWhiteSpace(customer?.TaxNumber))
            return false;

        var file = (rules ?? SalesTaxRulesService.Shared).For(customer.Address.Country);
        return file?.MemberOf == null || VatNumbers.CouldBeFrom(file.Country, customer.TaxNumber);
    }

    /// <summary>The agencies of the company's home registrations, as their rules files describe them.</summary>
    public static IEnumerable<TaxAgencyRule> HomeAgencies(CompanyData data, SalesTaxRulesService? rules = null) =>
        SalesTaxRegistrations.Of(data)
            .Where(r => r.IsHome && !r.IsOss)
            .Select(r => SalesTaxRegistrations.RulesOf(r, rules)?.Agency(r.AgencyId))
            .OfType<TaxAgencyRule>();

    /// <summary>The heading the invoice prints: the law's title for a registered seller while the template still has the heading it came with, otherwise the template's own.</summary>
    /// <param name="lineCodeIds">The tax codes of the invoice's lines, which can make it another kind of document, such as India's bill of supply for exempt goods.</param>
    public static string Title(string templateHeading, CompanyData data, Customer? customer, SalesTaxRulesService? rules = null,
        IEnumerable<string?>? lineCodeIds = null)
    {
        if (!FactoryHeadings.Contains(templateHeading.Trim()))
            return templateHeading;

        var agency = HomeAgencies(data, rules).FirstOrDefault(a => a.InvoiceTitle != null);
        if (agency == null)
            return templateHeading;

        var title = DocumentKind(data, agency, lineCodeIds, rules) is { } kind && agency.DocumentTitle(kind) is { } kindTitle
            ? kindTitle
            : string.IsNullOrWhiteSpace(customer?.TaxNumber) && agency.ConsumerInvoiceTitle != null
                ? agency.ConsumerInvoiceTitle
                : agency.InvoiceTitle!;
        var heading = templateHeading.Trim();
        return heading == heading.ToUpperInvariant() ? title.ToUpperInvariant() : title;
    }

    /// <summary>The kind of document a sale is issued on: the one the sales code of the business's filing method names, as every sale of an Indian composition dealer is on a bill of supply, otherwise the one every coded line shares; null for an invoice.</summary>
    public static string? DocumentKind(CompanyData data, TaxAgencyRule agency, IEnumerable<string?>? lineCodeIds, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        var registration = SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.IsHome && !r.IsOss && r.AgencyId == agency.Id);
        var file = registration == null ? null : SalesTaxRegistrations.RulesOf(registration, rules);
        var methodCode = file?.FilingMethods.FirstOrDefault(m => m.Id == registration!.FilingMethodId)?.DefaultSalesCode;
        if (methodCode != null && file!.Code(methodCode)?.DocumentKind is { } methodKind)
            return methodKind;

        var kinds = (lineCodeIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => CodeDocumentKind(id!, rules)).Distinct().ToList();
        return kinds.Count == 1 ? kinds[0] : null;
    }

    private static string? CodeDocumentKind(string codeId, SalesTaxRulesService rules)
    {
        var colon = codeId.IndexOf(':');
        if (colon <= 0 || codeId.StartsWith(TaxCodeCatalog.CustomPrefix, StringComparison.Ordinal) || codeId.Contains(TaxCodeCatalog.LocalJoin))
            return null;

        return rules.For(codeId[..colon])?.Code(codeId[(colon + 1)..])?.DocumentKind;
    }

    /// <summary>The customer's tax number in the words its own country prints numbers with, such as "TRN: 100123456700003", or null when that country's rules name none.</summary>
    public static string? CustomerNumberLine(CompanyData data, Customer customer, SalesTaxRulesService? rules = null)
    {
        static NumberFormatRule? General(TaxAgencyRule? agency) =>
            agency?.NumberFormats?.FirstOrDefault(f => f.BusinessTypes == null && f.Format.Contains(NumberFormatRule.Placeholder, StringComparison.Ordinal));

        rules ??= SalesTaxRulesService.Shared;
        var number = customer.TaxNumber?.Trim();
        if (string.IsNullOrEmpty(number))
            return null;

        var country = CustomerCountry(data, customer);
        var domestic = SameCountry(country, data.Settings.Company.Country);
        var format = (domestic ? HomeAgencies(data, rules).Select(General).FirstOrDefault(f => f != null) : null)
            ?? rules.For(country)?.Agencies.Where(a => a.Region == null).Select(General).FirstOrDefault(f => f != null);
        return format == null ? null : SalesTaxRegistrations.Formatted(format, number);
    }

    /// <summary>The customer's country, taken as the seller's own when the customer's address names none.</summary>
    public static string? CustomerCountry(CompanyData data, Customer? customer) =>
        string.IsNullOrWhiteSpace(customer?.Address.Country) ? data.Settings.Company.Country : customer.Address.Country;

    /// <summary>True when two country names or codes are the same country.</summary>
    public static bool SameCountry(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return string.IsNullOrWhiteSpace(a) == string.IsNullOrWhiteSpace(b);
        var codeA = Countries.Find(a)?.Code ?? a.Trim();
        var codeB = Countries.Find(b)?.Code ?? b.Trim();
        return string.Equals(codeA, codeB, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The wording the law requires on the invoices of a registration that counts tax when it is paid.</summary>
    public static IEnumerable<string> CashBasisNotes(CompanyData data, SalesTaxRulesService? rules = null) =>
        SalesTaxRegistrations.Of(data)
            .Select(r => (Reg: r, Method: SalesTaxRegistrations.RulesOf(r, rules)?.FilingMethods.FirstOrDefault(m => m.Id == r.FilingMethodId)))
            .Where(x => x.Method?.CashBasisNote != null && SalesTaxReturns.UsesCashBasis(x.Reg, x.Method))
            .Select(x => x.Method!.CashBasisNote!);

    /// <summary>The wording the company's country requires on an invoice to another business.</summary>
    public static string? BusinessNote(CompanyData data, Customer? customer, SalesTaxRulesService? rules = null) =>
        IsBusiness(customer, rules) ? (rules ?? SalesTaxRulesService.Shared).For(data.Settings.Company.Country)?.BusinessInvoiceNote : null;

    /// <summary>The day the tax on the invoice is due, which sets its rate, its return and its exchange rate: the supply date, or the issue date when the invoice comes first or no supply date is set.</summary>
    public static DateTime TaxPoint(Invoice invoice) => TaxPoint(invoice.IssueDate, invoice.SupplyDate);

    /// <summary>The tax point of an invoice issued and supplied on these days.</summary>
    public static DateTime TaxPoint(DateTime issued, DateTime? supplied) =>
        supplied is { } supply && supply.Date < issued.Date ? supply.Date : issued.Date;

    /// <summary>The exchange the invoice needs to show its tax in the seller's currency, or null when the law asks for none or the currencies match.</summary>
    public static HomeCurrencyRate? HomeCurrencyRateFor(Invoice invoice, CompanyData data, SalesTaxRulesService? rules = null)
    {
        var from = string.IsNullOrEmpty(invoice.OriginalCurrency) ? "USD" : invoice.OriginalCurrency.ToUpperInvariant();
        foreach (var agency in HomeAgencies(data, rules))
        {
            if (agency.HomeCurrencyTax is not { } rule || string.IsNullOrEmpty(agency.Currency)
                || string.Equals(agency.Currency, from, StringComparison.OrdinalIgnoreCase))
                continue;

            return new HomeCurrencyRate(from, agency.Currency.ToUpperInvariant(), RateDate(TaxPoint(invoice), rule.RateDay), agency.Id);
        }

        return null;
    }

    /// <summary>The exchanges the company's invoices need to show their tax in the seller's currency, each once.</summary>
    public static List<HomeCurrencyRate> HomeCurrencyRates(CompanyData data, SalesTaxRulesService? rules = null) =>
        data.Invoices.Select(i => HomeCurrencyRateFor(i, data, rules)).OfType<HomeCurrencyRate>().Distinct().ToList();

    /// <summary>The day whose rate the law converts with, counted from the tax point.</summary>
    public static DateTime RateDate(DateTime taxPoint, string rateDay)
    {
        var day = taxPoint.Date;
        switch (rateDay)
        {
            case HomeCurrencyTaxRule.DayBefore:
                return day.AddDays(-1);
            case HomeCurrencyTaxRule.LastWorkingDayBefore:
                do day = day.AddDays(-1);
                while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
                return day;
            default:
                return day;
        }
    }

    /// <summary>The tax the invoice charges for the agency, or all of its tax when no part names an agency.</summary>
    public static decimal TaxFor(Invoice invoice, string agencyId)
    {
        var charged = invoice.TaxParts.Where(p => !p.ReverseCharge).ToList();
        if (charged.Count == 0)
            return Math.Max(0m, invoice.TaxAmount);
        return Math.Max(0m, charged.Where(p => p.AgencyId == agencyId).Sum(p => p.Amount));
    }

    /// <summary>An amount converted at a rate and rounded to the target currency's places.</summary>
    public static decimal Convert(decimal amount, decimal rate, string to) =>
        Math.Round(amount * rate, CurrencyInfo.GetByCode(to).DecimalPlaces, MidpointRounding.AwayFromZero);

    /// <summary>A rate as an invoice prints it, with up to six places.</summary>
    public static string RateText(decimal rate) => rate.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>What a line's code charges, as its rate column prints it: a percent, a word for a sale that carries none, or nothing for a sale outside the tax.</summary>
    public static string LineRate(string? codeId, ResolvedTaxCode? code, ITranslationProvider t)
    {
        if (string.IsNullOrEmpty(codeId) || code == null || !ShowsRate(code))
            return string.Empty;
        if (code.Treatment == TaxTreatment.ReverseCharge || codeId.Contains("reverse-charge", StringComparison.OrdinalIgnoreCase))
            return t.Translate("Reverse charge");
        if (code.Treatment == TaxTreatment.Exempt)
            return t.Translate("Exempt");
        return TaxCodeNames.Percent(code.Percent);
    }

    /// <summary>True when a line's code is one an invoice reports a rate for, which leaves out sales outside the tax, such as a business with no registration makes, and codes whose invoices may not mention tax.</summary>
    public static bool ShowsRate(ResolvedTaxCode? code) =>
        code != null && !code.NoTaxMention
        && (code.Treatment != TaxTreatment.OutOfScope || code.Id.Contains("reverse-charge", StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the invoice's summary rows add up to its amount before tax: every line has one rate, so no line is counted twice or in part.</summary>
    public static bool SummaryAddsUp(IReadOnlyList<ResolvedTaxCode?> codes) =>
        codes.Count > 0 && codes.All(c => c != null && !c.NoTaxMention && c.ExemptPerItem == null
                                          && (c.Treatment == TaxTreatment.ReverseCharge || c.Parts.Count(p => p.Percent != 0) <= 1));

    /// <summary>The amount before tax of each line that carries no tax, with the invoice's discount, fee and shipping shared over the lines as the tax is.</summary>
    public static List<TaxSummaryRow> UntaxedRows(Invoice invoice, Func<string?, ResolvedTaxCode?> codeOf, ITranslationProvider t)
    {
        var lines = invoice.LineItems;
        var subtotal = InvoiceMath.Subtotal(lines);
        var discount = InvoiceMath.Discount(subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent);
        var fee = InvoiceMath.CustomFee(subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent);
        var rows = new List<TaxSummaryRow>();
        foreach (var line in lines)
        {
            var code = codeOf(line.TaxCodeId);
            if (code == null || ShowsRate(code) && code.Percent != 0 && code.Treatment != TaxTreatment.ReverseCharge)
                continue;

            var share = subtotal > 0 ? line.Subtotal / subtotal : 1m / lines.Count;
            var net = line.Subtotal + (fee + invoice.ShippingAmount - discount) * share;
            var label = ShowsRate(code) ? LineRate(line.TaxCodeId, code, t) : t.Translate("Outside the scope of tax");
            var index = rows.FindIndex(r => r.Label == label);
            if (index >= 0)
                rows[index] = rows[index] with { Net = rows[index].Net + net };
            else
                rows.Add(new TaxSummaryRow(label, net, 0m));
        }

        return rows.Select(r => r with { Net = Math.Max(0m, TaxPartMath.Round(r.Net)) }).ToList();
    }

    /// <summary>The app's own rate for the exchange, from rates already fetched, or null.</summary>
    public static decimal? CachedRate(string from, string to, DateTime date) =>
        ExchangeRateService.Instance?.GetExchangeRate(from, to, date) is decimal rate && rate > 0 ? rate : null;

    /// <summary>The central bank's rate the law names for the exchange, from rates already fetched, or null.</summary>
    public static CentralBankRate? CachedBankRate(HomeCurrencyRate need) => CentralBankRateService.Instance?.TryGet(need);

    /// <summary>The rate the invoice converts its tax to the seller's currency at: the central bank's the law names once it has been fetched, otherwise the app's own rate for the day. Null when neither is here yet.</summary>
    public static (decimal Rate, CentralBankRate? Bank)? ConversionRate(HomeCurrencyRate need,
        Func<HomeCurrencyRate, CentralBankRate?>? bankRate = null, Func<string, string, DateTime, decimal?>? rate = null)
    {
        if ((bankRate ?? CachedBankRate)(need) is { Rate: > 0 } bank)
            return (bank.Rate, bank);
        return (rate ?? CachedRate)(need.From, need.To, need.Date) is { } own and > 0 ? (own, null) : null;
    }

    /// <summary>The rate the invoice needs to show its tax in the seller's currency that has not been fetched yet, or null.</summary>
    public static HomeCurrencyRate? MissingRate(Invoice invoice, CompanyData data, SalesTaxRulesService? rules = null)
    {
        if (HomeCurrencyRateFor(invoice, data, rules) is not { } need || ExchangeRateService.Instance is null)
            return null;
        if (CachedBankRate(need) != null)
            return null;
        // The bank's rate is waited for while it can still arrive, so the invoice is not drawn first at the app's own rate and then redrawn at the bank's.
        if (CentralBankRateService.Instance is { } banks && !banks.IsSettled(need))
            return need;
        return CachedRate(need.From, need.To, need.Date) == null ? need : null;
    }

    /// <summary>Fetches the rate an invoice needs to show its tax in the seller's currency, so the next render has it: the central bank's the law names, or the app's own when the bank has none; does nothing offline.</summary>
    public static async Task WarmHomeCurrencyRateAsync(Invoice invoice, CompanyData data, SalesTaxRulesService? rules = null)
    {
        if (HomeCurrencyRateFor(invoice, data, rules) is not { } need)
            return;

        try
        {
            if (CentralBankRateService.Instance is { } banks && await banks.FetchAsync(need) != null)
                return;
            if (ExchangeRateService.Instance is { } service)
                await service.GetExchangeRateAsync(need.From, need.To, need.Date);
        }
        catch (Exception)
        {
            // A missing rate only leaves the line off, which the next render with a connection fills in.
        }
    }
}
