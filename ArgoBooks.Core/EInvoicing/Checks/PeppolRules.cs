using System.Text.RegularExpressions;
using ArgoBooks.Core.EInvoicing.Model;
using static ArgoBooks.Core.EInvoicing.Checks.EInvoiceCheckContext;

namespace ArgoBooks.Core.EInvoicing.Checks;

/// <summary>The rules of Peppol BIS Billing 3.0 (3.0.22), its German and Italian national rules included.</summary>
internal static partial class PeppolRules
{
    private static readonly HashSet<string> InvoiceCodes =
        ["71", "80", "82", "84", "102", "218", "219", "326", "331", "380", "382", "383", "384", "386", "388", "393", "395", "553", "575", "623", "780", "817", "870", "875", "876", "877"];

    private static readonly HashSet<string> CreditCodes = ["381", "396", "81", "83", "532"];

    [GeneratedRegex(@"^urn:fdc:peppol\.eu:2017:poacc:billing:((\d\d)|(xx)):1\.0$")]
    private static partial Regex Process();

    public static void Run(EInvoiceCheckContext c)
    {
        var d = c.Document;
        Core(c);

        if (d.Source != null)
            c.Check(d.Specification?.Trim().StartsWith(EInvoiceProfiles.PeppolId, StringComparison.Ordinal) == true, "PEPPOL-EN16931-R004");
        if (Has(d.BusinessProcess))
            c.Check(Process().IsMatch(d.BusinessProcess!.Trim()), "PEPPOL-EN16931-R007");
        // The correction reason is written as a note of its own, so it counts towards R002's one note.
        c.Check(d.Notes.Count + (Has(d.CorrectionReason) ? 1 : 0) <= 1 || c.SellerAndBuyerIn("DE"), "PEPPOL-EN16931-R002");
        c.Check(Has(d.BuyerReference) || Has(d.OrderReference), "PEPPOL-EN16931-R003");

        var type = d.TypeCode.Trim();
        if (c.IsCreditNote)
            c.Check(CreditCodes.Contains(type), "PEPPOL-EN16931-P0101");
        else
            c.Check(InvoiceCodes.Contains(type), "PEPPOL-EN16931-P0100");
        if (type is "326" or "389")
            c.Check(c.SellerAndBuyerIn("DE"), "PEPPOL-EN16931-P0112");
        if (type == "384")
            c.Check(c.SellerAndBuyerIn("DE") || (SupplierCountry(d) == "SK" && CustomerCountry(d) == "SK"), "PEPPOL-EN16931-P0112");

        foreach (var row in d.VatBreakdown.Where(r => Has(r.ExemptionReasonCode)))
        {
            var (code, category) = row.ExemptionReasonCode!.Trim().ToUpperInvariant() switch
            {
                "VATEX-EU-G" => ("PEPPOL-EN16931-P0104", "G"),
                "VATEX-EU-O" => ("PEPPOL-EN16931-P0105", "O"),
                "VATEX-EU-IC" => ("PEPPOL-EN16931-P0106", "K"),
                "VATEX-EU-AE" => ("PEPPOL-EN16931-P0107", "AE"),
                "VATEX-EU-D" => ("PEPPOL-EN16931-P0108", "E"),
                "VATEX-EU-F" => ("PEPPOL-EN16931-P0109", "E"),
                "VATEX-EU-I" => ("PEPPOL-EN16931-P0110", "E"),
                "VATEX-EU-J" => ("PEPPOL-EN16931-P0111", "E"),
                _ => ((string?)null, (string?)null)
            };
            if (code != null)
                c.Check(row.Category.Trim() == category, code);
        }

        if (c.SellerAndBuyerIn("DE"))
            XRechnungRules.German(c, peppol: true);

        if (d.Seller.Address.CountryCode == "IT")
        {
            if (Has(d.Seller.TaxRegistrationId))
                c.Check(d.Seller.TaxRegistrationId!.Trim().Length is >= 11 and <= 16, "IT-R-001");
            c.Check(Has(d.Seller.Address.Line1), "IT-R-002");
            c.Check(Has(d.Seller.Address.City), "IT-R-003");
            c.Check(Has(d.Seller.Address.PostCode), "IT-R-004");
        }
    }

    /// <summary>The Peppol rules XRechnung also applies.</summary>
    public static void Core(EInvoiceCheckContext c)
    {
        var d = c.Document;
        if (d.Source != null)
            c.Check(Has(d.BusinessProcess), "PEPPOL-EN16931-R001");
        if (Has(d.TaxCurrency))
            c.Check(d.TaxCurrency!.Trim() != d.Currency.Trim(), "PEPPOL-EN16931-R005");
        c.Check(d.Buyer.ElectronicAddress is { } buyer && Has(buyer.Value), "PEPPOL-EN16931-R010");
        c.Check(d.Seller.ElectronicAddress is { } seller && Has(seller.Value), "PEPPOL-EN16931-R020");

        foreach (var ac in d.AllowancesCharges)
            Percentages(c, ac, null);

        if (d.Totals.TaxTotalInTaxCurrency is { } converted)
            c.Check(Math.Sign(converted) == Math.Sign(d.Totals.TaxTotal), "PEPPOL-EN16931-R055");

        foreach (var payment in d.PaymentInstructions.Where(p => p.MeansCode.Trim() is "49" or "59"))
            c.Check(Has(payment.DirectDebitMandate), "PEPPOL-EN16931-R061");

        for (var i = 0; i < d.Lines.Count; i++)
        {
            var line = d.Lines[i];
            foreach (var ac in line.AllowancesCharges)
                Percentages(c, ac, i);

            if (line.GrossPrice is { } gross)
                c.Check(line.NetPrice == gross - (line.PriceDiscount ?? 0m), "PEPPOL-EN16931-R046", i);

            if (line.Period is { } period && d.InvoicePeriod is { } invoicePeriod)
            {
                if (period.Start is { } start && invoicePeriod.Start is { } from)
                    c.Check(start >= from, "PEPPOL-EN16931-R110", i);
                if (period.End is { } end && invoicePeriod.End is { } to)
                    c.Check(end <= to, "PEPPOL-EN16931-R111", i);
            }

            var baseQuantity = line.BaseQuantity is { } b and not 0 ? b : 1m;
            var expected = line.Quantity * (line.NetPrice / baseQuantity) + line.AllowancesCharges.Where(a => a.IsCharge).Sum(a => a.Amount)
                           - line.AllowancesCharges.Where(a => !a.IsCharge).Sum(a => a.Amount);
            if (c.Profile == EInvoiceProfile.PeppolBis)
                c.Check(Math.Abs(line.NetAmount - expected) <= 0.02m, "PEPPOL-EN16931-R120", i);
            if (line.BaseQuantity is { } q)
                c.Check(q > 0, "PEPPOL-EN16931-R121", i);
            if (Has(line.BaseQuantityUnitCode))
                c.Check(line.BaseQuantityUnitCode!.Trim() == line.UnitCode.Trim(), "PEPPOL-EN16931-R130", i);
        }
    }

    /// <summary>The Schematron's supplierCountry: the VAT number's prefix, then the tax representative's, then the address.</summary>
    private static string SupplierCountry(EInvoiceDocument d) =>
        Prefix(d.Seller.VatId) ?? Prefix(d.SellerTaxRepresentative?.VatId) ?? d.Seller.Address.CountryCode.Trim().ToUpperInvariant();

    /// <summary>The Schematron's customerCountry: the VAT number's prefix, then the address.</summary>
    private static string CustomerCountry(EInvoiceDocument d) => Prefix(d.Buyer.VatId) ?? d.Buyer.Address.CountryCode.Trim().ToUpperInvariant();

    private static string? Prefix(string? vatId) => vatId?.Trim() is { Length: >= 2 } vat ? vat[..2].ToUpperInvariant() : null;

    private static void Percentages(EInvoiceCheckContext c, EInvoiceAllowanceCharge ac, int? line)
    {
        if (ac.Percent != null)
            c.Check(ac.BaseAmount != null, "PEPPOL-EN16931-R041", line);
        if (ac.BaseAmount != null)
            c.Check(ac.Percent != null, "PEPPOL-EN16931-R042", line);
        if (ac is { BaseAmount: { } amountBase, Percent: { } percent })
            c.Check(Math.Abs(ac.Amount - Math.Round(amountBase * percent / 100m, 2, MidpointRounding.AwayFromZero)) <= 0.02m, "PEPPOL-EN16931-R040", line);
    }
}

/// <summary>The rules of the German CIUS XRechnung 3.0 (KoSIT Schematron 2.6.0), and the German national rules Peppol applies between German parties.</summary>
internal static partial class XRechnungRules
{
    [GeneratedRegex(@"^#(SKONTO)#TAGE=([0-9]+#PROZENT=[0-9]+\.[0-9]{2})(#BASISBETRAG=-?[0-9]+\.[0-9]{2})?#$")]
    private static partial Regex Skonto();

    public static void Run(EInvoiceCheckContext c)
    {
        PeppolRules.Core(c);
        German(c, peppol: false);
    }

    /// <summary>The BR-DE rules, or with <paramref name="peppol"/> their DE-R copies in Peppol BIS.</summary>
    public static void German(EInvoiceCheckContext c, bool peppol)
    {
        var d = c.Document;
        string Code(string xr, string de) => peppol ? de : xr;

        c.Check(d.PaymentInstructions.Count > 0, Code("BR-DE-1", "DE-R-001"));
        c.Check(d.Seller.Contact != null, Code("BR-DE-2", "DE-R-002"));
        c.Check(Has(d.Seller.Address.City), Code("BR-DE-3", "DE-R-003"));
        c.Check(Has(d.Seller.Address.PostCode), Code("BR-DE-4", "DE-R-004"));
        c.Check(Has(d.Seller.Contact?.Name), Code("BR-DE-5", "DE-R-005"));
        c.Check(Has(d.Seller.Contact?.Phone), Code("BR-DE-6", "DE-R-006"));
        c.Check(Has(d.Seller.Contact?.Email), Code("BR-DE-7", "DE-R-007"));
        c.Check(Has(d.Buyer.Address.City), Code("BR-DE-8", "DE-R-008"));
        c.Check(Has(d.Buyer.Address.PostCode), Code("BR-DE-9", "DE-R-009"));
        if (d.Delivery?.Address is { } deliverTo)
        {
            c.Check(Has(deliverTo.City), Code("BR-DE-10", "DE-R-010"));
            c.Check(Has(deliverTo.PostCode), Code("BR-DE-11", "DE-R-011"));
        }

        c.Check(Has(d.BuyerReference), Code("BR-DE-15", "DE-R-015"));
        if (c.UsedCategories().Any(x => x.Trim() is "S" or "Z" or "E" or "AE" or "K" or "G" or "L" or "M"))
            c.Check(Has(d.Seller.VatId) || Has(d.Seller.TaxRegistrationId) || Has(d.SellerTaxRepresentative?.VatId), Code("BR-DE-16", "DE-R-016"));

        if (Has(d.PaymentTerms) && d.PaymentTerms!.Contains('#'))
        {
            var lines = d.PaymentTerms.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith('#')).ToList();
            var tail = d.PaymentTerms[(d.PaymentTerms.LastIndexOf('#') + 1)..];
            c.Check(lines.All(l => Skonto().IsMatch(l)) && tail.TrimStart(' ', '\t', '\r').StartsWith('\n'), Code("BR-DE-18", "DE-R-018"));
        }

        var names = d.Attachments.Where(a => a.Content != null && Has(a.FileName)).Select(a => a.FileName!.Trim().ToLowerInvariant()).ToList();
        c.Check(names.Count == names.Distinct().Count(), Code("BR-DE-22", "DE-R-022"));

        foreach (var payment in d.PaymentInstructions)
        {
            var transfer = payment.CreditTransfers.Count > 0;
            var card = Has(payment.CardLastDigits);
            var debit = Has(payment.DirectDebitMandate) || Has(payment.DebitedAccount);
            switch (payment.MeansCode.Trim())
            {
                case "30" or "58":
                    c.Check(transfer, Code("BR-DE-23-a", "DE-R-023-1"));
                    c.Check(!card && !debit, Code("BR-DE-23-b", "DE-R-023-2"));
                    break;
                case "48" or "54" or "55":
                    c.Check(card, Code("BR-DE-24-a", "DE-R-024-1"));
                    c.Check(!transfer && !debit, Code("BR-DE-24-b", "DE-R-024-2"));
                    break;
                case "59":
                    c.Check(debit, Code("BR-DE-25-a", "DE-R-025-1"));
                    c.Check(!transfer && !card, Code("BR-DE-25-b", "DE-R-025-2"));
                    break;
            }

            if (debit)
            {
                var creditorId = d.Seller.Identifiers.Concat(d.Payee?.Identifiers ?? []).Any(i => i.Scheme == "SEPA" && Has(i.Value));
                c.Check(creditorId, Code("BR-DE-30", "DE-R-030"));
                c.Check(Has(payment.DebitedAccount), Code("BR-DE-31", "DE-R-031"));
            }
        }
    }
}
