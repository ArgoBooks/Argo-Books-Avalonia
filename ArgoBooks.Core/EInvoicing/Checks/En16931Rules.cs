using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using static ArgoBooks.Core.EInvoicing.Checks.EInvoiceCheckContext;

namespace ArgoBooks.Core.EInvoicing.Checks;

/// <summary>The fields a problem can point at when one rule covers both the seller and the buyer.</summary>
internal static class EInvoiceFields
{
    public static EInvoiceFieldRef Company(string name) => new() { Target = EInvoiceFieldTarget.Company, Name = name };
    public static EInvoiceFieldRef Customer(string name) => new() { Target = EInvoiceFieldTarget.Customer, Name = name };
    public static EInvoiceFieldRef Invoice(string name) => new() { Target = EInvoiceFieldTarget.Invoice, Name = name };
    public static EInvoiceFieldRef Settings(string name) => new() { Target = EInvoiceFieldTarget.Settings, Name = name };
}

/// <summary>The EN 16931 business rules (BR-01 to BR-65, BR-CO, BR-DEC and the VAT category rules), as in the CEN validation artefacts 1.3.17.</summary>
internal static class En16931Rules
{
    private static readonly (string Category, string Prefix)[] Categories =
    [
        ("S", "BR-S"), ("Z", "BR-Z"), ("E", "BR-E"), ("AE", "BR-AE"), ("K", "BR-IC"), ("G", "BR-G"), ("O", "BR-O"), ("L", "BR-IG"), ("M", "BR-IP")
    ];

    /// <summary>XPath's round to the cent, which takes halves up, as the Schematron does.</summary>
    internal static decimal R2(decimal value) => Math.Floor(value * 100m + 0.5m) / 100m;

    internal static int Decimals(decimal value) => (decimal.GetBits(value)[3] >> 16) & 0xFF;

    public static void Run(EInvoiceCheckContext c)
    {
        var d = c.Document;

        if (d.Source != null)
            c.Check(Has(d.Specification), "BR-01");
        c.Check(Has(d.Number), "BR-02");
        c.Check(d.IssueDate != default, "BR-03");
        c.Check(Has(d.TypeCode), "BR-04");
        c.Check(Has(d.Currency), "BR-05");
        c.Check(Has(d.Seller.Name), "BR-06");
        c.Check(Has(d.Buyer.Name), "BR-07");
        c.Check(Has(d.Seller.Address.CountryCode), "BR-09");
        c.Check(Has(d.Buyer.Address.CountryCode), "BR-11");
        c.Check(d.Lines.Count > 0, "BR-16");

        if (d.Payee is { } payee)
            c.Check(Has(payee.Name), "BR-17");
        if (d.SellerTaxRepresentative is { } rep)
        {
            c.Check(Has(rep.Name), "BR-18");
            c.Check(Has(rep.Address.CountryCode), "BR-20");
            c.Check(Has(rep.VatId), "BR-56");
        }

        if (d.InvoicePeriod is { } period)
        {
            c.Check(period.Start == null || period.End == null || period.End >= period.Start, "BR-29");
            c.Check(period.Start != null || period.End != null, "BR-CO-19");
        }

        c.Check(d.TaxPointDate == null || d.TaxPointDateCode == null, "BR-CO-03");

        Lines(c);
        DocumentAllowances(c);
        Payments(c);

        foreach (var row in d.VatBreakdown)
            c.Check(Has(row.Category), "BR-47");
        foreach (var attachment in d.Attachments)
            c.Check(Has(attachment.Id), "BR-52");
        if (Has(d.TaxCurrency))
            c.Check(d.Totals.TaxTotalInTaxCurrency != null, "BR-53");
        foreach (var preceding in d.PrecedingInvoices)
            c.Check(Has(preceding.Number), "BR-55");
        if (d.Delivery?.Address is { } deliverTo)
            c.Check(Has(deliverTo.CountryCode), "BR-57");
        if (d.Seller.ElectronicAddress is { } sellerAddress)
            c.Check(Has(sellerAddress.Scheme), "BR-62");
        if (d.Buyer.ElectronicAddress is { } buyerAddress)
            c.Check(Has(buyerAddress.Scheme), "BR-63");

        VatPrefix(c, d.Seller.VatId, EInvoiceFields.Settings("SalesTaxRegistrations"));
        VatPrefix(c, d.SellerTaxRepresentative?.VatId, null);
        VatPrefix(c, d.Buyer.VatId, EInvoiceFields.Customer("TaxNumber"));

        c.Check(Has(d.Seller.VatId) || d.Seller.Identifiers.Any(i => Has(i.Value) && i.Scheme != "SEPA") || Has(d.Seller.LegalRegistrationId?.Value), "BR-CO-26");

        Totals(c);
        Decimals(c);
        foreach (var (category, prefix) in Categories)
            CategoryRules(c, category, prefix);
        OutOfScope(c);
        IntraCommunity(c);
        SplitPayment(c);
    }

    private static void Lines(EInvoiceCheckContext c)
    {
        for (var i = 0; i < c.Document.Lines.Count; i++)
        {
            var line = c.Document.Lines[i];
            c.Check(Has(line.Id), "BR-21", i);
            c.Check(Has(line.UnitCode), "BR-23", i);
            c.Check(Has(line.Name), "BR-25", i);
            c.Check(line.NetPrice >= 0, "BR-27", i);
            c.Check(line.GrossPrice is not < 0, "BR-28", i);
            c.Check(Has(line.VatCategory), "BR-CO-04", i);
            if (line.Period is { } period)
            {
                c.Check(period.Start == null || period.End == null || period.End >= period.Start, "BR-30", i);
                c.Check(period.Start != null || period.End != null, "BR-CO-20", i);
            }

            foreach (var ac in line.AllowancesCharges)
            {
                var hasReason = Has(ac.Reason) || Has(ac.ReasonCode);
                c.Check(hasReason, ac.IsCharge ? "BR-44" : "BR-42", i);
                c.Check(hasReason, ac.IsCharge ? "BR-CO-24" : "BR-CO-23", i);
            }

            if (line.StandardItemId is { } standard)
                c.Check(Has(standard.Scheme), "BR-64", i);
            foreach (var classification in line.Classifications)
                c.Check(Has(classification.Scheme), "BR-65", i);
            foreach (var attribute in line.Attributes)
                c.Check(Has(attribute.Name) && Has(attribute.Value), "BR-54", i);
        }
    }

    private static void DocumentAllowances(EInvoiceCheckContext c)
    {
        foreach (var ac in c.Document.AllowancesCharges)
        {
            var hasReason = Has(ac.Reason) || Has(ac.ReasonCode);
            if (ac.IsCharge)
            {
                c.Check(Has(ac.VatCategory), "BR-37");
                c.Check(hasReason, "BR-38");
                c.Check(hasReason, "BR-CO-22");
            }
            else
            {
                c.Check(Has(ac.VatCategory), "BR-32");
                c.Check(hasReason, "BR-33");
                c.Check(hasReason, "BR-CO-21");
            }
        }
    }

    private static void Payments(EInvoiceCheckContext c)
    {
        foreach (var payment in c.Document.PaymentInstructions)
        {
            c.Check(Has(payment.MeansCode), "BR-49");
            foreach (var transfer in payment.CreditTransfers)
                c.Check(Has(transfer.AccountId), "BR-50");
            if (payment.MeansCode.Trim() is "30" or "58")
                c.Check(payment.CreditTransfers.Any(t => Has(t.AccountId)), "BR-61");
        }
    }

    private static void VatPrefix(EInvoiceCheckContext c, string? vatId, EInvoiceFieldRef? field)
    {
        if (!Has(vatId))
            return;
        var prefix = vatId!.Trim().Length >= 2 ? vatId.Trim()[..2] : vatId.Trim();
        c.Check(EInvoiceCodeLists.Countries.Contains(prefix) || prefix is "1A" or "EL" or "XI", "BR-CO-09", field: field);
    }

    private static void Totals(EInvoiceCheckContext c)
    {
        var d = c.Document;
        var t = d.Totals;
        var allowances = d.AllowancesCharges.Where(a => !a.IsCharge).Sum(a => a.Amount);
        var charges = d.AllowancesCharges.Where(a => a.IsCharge).Sum(a => a.Amount);

        c.Check(t.LineNetTotal == R2(d.Lines.Sum(l => l.NetAmount)), "BR-CO-10");
        c.Check(t.AllowanceTotal == R2(allowances), "BR-CO-11");
        c.Check(t.ChargeTotal == R2(charges), "BR-CO-12");
        c.Check(t.TaxExclusive == R2(t.LineNetTotal + t.ChargeTotal - t.AllowanceTotal), "BR-CO-13");
        c.Check(d.VatBreakdown.Count == 0 || t.TaxTotal == R2(d.VatBreakdown.Sum(v => v.TaxAmount)), "BR-CO-14");
        c.Check(t.TaxInclusive == R2(t.TaxExclusive + t.TaxTotal), "BR-CO-15");
        c.Check(t.Payable == R2(t.TaxInclusive - t.Prepaid + t.Rounding), "BR-CO-16");
        c.Check(d.VatBreakdown.Count > 0, "BR-CO-18");

        foreach (var row in d.VatBreakdown)
        {
            var expected = R2(Math.Abs(row.TaxableAmount) * row.Rate / 100m);
            var ok = row.Category == EInvoiceVatCategories.OutOfScope || Math.Round(row.Rate, MidpointRounding.ToPositiveInfinity) == 0
                ? Math.Round(row.TaxAmount, MidpointRounding.ToPositiveInfinity) == 0
                : Math.Abs(row.TaxAmount) - 1 < expected && Math.Abs(row.TaxAmount) + 1 > expected;
            c.Check(ok, "BR-CO-17");
        }
    }

    private static void Decimals(EInvoiceCheckContext c)
    {
        var d = c.Document;
        void Two(decimal? value, string code, int? line = null)
        {
            if (value is { } v)
                c.Check(Decimals(v) <= 2, code, line);
        }

        foreach (var ac in d.AllowancesCharges)
        {
            Two(ac.Amount, ac.IsCharge ? "BR-DEC-05" : "BR-DEC-01");
            Two(ac.BaseAmount, ac.IsCharge ? "BR-DEC-06" : "BR-DEC-02");
        }

        var t = d.Totals;
        Two(t.LineNetTotal, "BR-DEC-09");
        Two(t.AllowanceTotal, "BR-DEC-10");
        Two(t.ChargeTotal, "BR-DEC-11");
        Two(t.TaxExclusive, "BR-DEC-12");
        Two(t.TaxTotal, "BR-DEC-13");
        Two(t.TaxInclusive, "BR-DEC-14");
        Two(t.TaxTotalInTaxCurrency, "BR-DEC-15");
        Two(t.Prepaid, "BR-DEC-16");
        Two(t.Rounding, "BR-DEC-17");
        Two(t.Payable, "BR-DEC-18");
        foreach (var row in d.VatBreakdown)
        {
            Two(row.TaxableAmount, "BR-DEC-19");
            Two(row.TaxAmount, "BR-DEC-20");
        }

        for (var i = 0; i < d.Lines.Count; i++)
        {
            var line = d.Lines[i];
            Two(line.NetAmount, "BR-DEC-23", i);
            foreach (var ac in line.AllowancesCharges)
            {
                Two(ac.Amount, ac.IsCharge ? "BR-DEC-27" : "BR-DEC-24", i);
                Two(ac.BaseAmount, ac.IsCharge ? "BR-DEC-28" : "BR-DEC-25", i);
            }
        }
    }

    private static void CategoryRules(EInvoiceCheckContext c, string category, string prefix)
    {
        var d = c.Document;
        var lines = d.Lines.Select((l, i) => (Line: l, Index: i)).Where(x => x.Line.VatCategory.Trim() == category).ToList();
        var allowances = d.AllowancesCharges.Where(a => !a.IsCharge && a.VatCategory?.Trim() == category).ToList();
        var charges = d.AllowancesCharges.Where(a => a.IsCharge && a.VatCategory?.Trim() == category).ToList();
        var rows = d.VatBreakdown.Where(v => v.Category.Trim() == category).ToList();

        if (lines.Count > 0 || allowances.Count > 0 || charges.Count > 0)
            c.Check(category is "S" or "L" or "M" ? rows.Count >= 1 : rows.Count == 1, prefix + "-01");

        var sellerAny = Has(d.Seller.VatId) || Has(d.Seller.TaxRegistrationId) || Has(d.SellerTaxRepresentative?.VatId);
        var sellerVat = Has(d.Seller.VatId) || Has(d.SellerTaxRepresentative?.VatId);
        var ids = category switch
        {
            "AE" => sellerAny && (Has(d.Buyer.VatId) || Has(d.Buyer.LegalRegistrationId?.Value)),
            "K" => sellerVat && Has(d.Buyer.VatId),
            "G" => sellerVat,
            "O" => !sellerVat && !Has(d.Buyer.VatId),
            _ => sellerAny
        };
        if (lines.Count > 0)
            c.Check(ids, prefix + "-02");
        if (allowances.Count > 0)
            c.Check(ids, prefix + "-03");
        if (charges.Count > 0)
            c.Check(ids, prefix + "-04");

        bool RateOk(decimal? rate) => category switch
        {
            "S" => rate > 0,
            "O" => rate == null,
            "L" or "M" => rate >= 0,
            _ => rate == 0
        };
        foreach (var (line, index) in lines)
            c.Check(RateOk(line.VatRate), prefix + "-05", index);
        foreach (var ac in allowances)
            c.Check(RateOk(ac.VatRate), prefix + "-06");
        foreach (var ac in charges)
            c.Check(RateOk(ac.VatRate), prefix + "-07");

        foreach (var row in rows)
        {
            var perRate = category is "S" or "L" or "M";
            bool Matches(decimal? rate) => !perRate || rate == row.Rate;
            var sum = lines.Where(x => Matches(x.Line.VatRate)).Sum(x => x.Line.NetAmount)
                      + charges.Where(a => Matches(a.VatRate)).Sum(a => a.Amount)
                      - allowances.Where(a => Matches(a.VatRate)).Sum(a => a.Amount);
            if (perRate)
            {
                var used = lines.Any(x => Matches(x.Line.VatRate)) || allowances.Concat(charges).Any(a => Matches(a.VatRate));
                c.Check(used && row.TaxableAmount - 1 < sum && row.TaxableAmount + 1 > sum, prefix + "-08");
                var expected = R2(Math.Abs(row.TaxableAmount) * row.Rate / 100m);
                c.Check(Math.Abs(row.TaxAmount) - 1 < expected && Math.Abs(row.TaxAmount) + 1 > expected, prefix + "-09");
            }
            else
            {
                c.Check(row.TaxableAmount == sum, prefix + "-08");
                c.Check(row.TaxAmount == 0, prefix + "-09");
            }

            var hasReason = Has(row.ExemptionReason) || Has(row.ExemptionReasonCode);
            c.Check(category is "S" or "Z" or "L" or "M" ? !hasReason : hasReason, prefix + "-10");
        }
    }

    private static void OutOfScope(EInvoiceCheckContext c)
    {
        var d = c.Document;
        if (!d.VatBreakdown.Any(v => v.Category.Trim() == EInvoiceVatCategories.OutOfScope))
            return;
        c.Check(d.VatBreakdown.All(v => v.Category.Trim() == EInvoiceVatCategories.OutOfScope), "BR-O-11");
        c.Check(d.Lines.All(l => l.VatCategory.Trim() == EInvoiceVatCategories.OutOfScope), "BR-O-12");
        c.Check(d.AllowancesCharges.Where(a => !a.IsCharge).All(a => a.VatCategory?.Trim() == EInvoiceVatCategories.OutOfScope), "BR-O-13");
        c.Check(d.AllowancesCharges.Where(a => a.IsCharge).All(a => a.VatCategory?.Trim() == EInvoiceVatCategories.OutOfScope), "BR-O-14");
    }

    private static void IntraCommunity(EInvoiceCheckContext c)
    {
        var d = c.Document;
        if (!d.VatBreakdown.Any(v => v.Category.Trim() == EInvoiceVatCategories.IntraCommunity))
            return;
        c.Check(d.Delivery?.Date != null || d.InvoicePeriod is { Start: not null } or { End: not null }, "BR-IC-11");
        c.Check(d.Delivery?.Address?.CountryCode is { Length: > 1 }, "BR-IC-12");
    }

    private static void SplitPayment(EInvoiceCheckContext c)
    {
        var d = c.Document;
        var categories = c.UsedCategories().Concat(d.VatBreakdown.Select(v => v.Category)).Select(x => x.Trim()).ToHashSet();
        if (!categories.Contains("B"))
            return;
        var countries = new[] { d.Seller.Address, d.Buyer.Address, d.Delivery?.Address, d.SellerTaxRepresentative?.Address, d.Payee?.Address }
            .OfType<EInvoiceAddress>().Select(a => a.CountryCode).Where(Has);
        c.Check(countries.All(code => code == "IT"), "BR-B-01");
        c.Check(!categories.Contains("S"), "BR-B-02");
    }
}

/// <summary>The EN 16931 code list rules (BR-CL), checked against the lists in the CEN artefacts.</summary>
internal static class CodeListRules
{
    public static void Run(EInvoiceCheckContext c)
    {
        var d = c.Document;
        c.Check(EInvoiceCodeLists.InvoiceTypes.Contains(d.TypeCode.Trim()) || EInvoiceCodeLists.CreditNoteTypes.Contains(d.TypeCode.Trim()), "BR-CL-01");
        c.Check(EInvoiceCodeLists.Currencies.Contains(d.Currency.Trim()), "BR-CL-04");
        if (Has(d.TaxCurrency))
            c.Check(EInvoiceCodeLists.Currencies.Contains(d.TaxCurrency!.Trim()), "BR-CL-05");
        if (Has(d.TaxPointDateCode))
            c.Check(EInvoiceCodeLists.TaxPointDateCodes.Contains(d.TaxPointDateCode!.Trim()), "BR-CL-06");
        foreach (var note in d.Notes.Where(n => Has(n.SubjectCode)))
            c.Check(EInvoiceCodeLists.NoteSubjects.Contains(note.SubjectCode!.Trim()), "BR-CL-08");

        void Identifier(EInvoiceId? id, string code, bool sepaAllowed = false)
        {
            if (id is { Scheme: { } scheme } && Has(scheme))
                c.Check(EInvoiceCodeLists.Icd.Contains(scheme.Trim()) || (sepaAllowed && scheme.Trim() == "SEPA"), code);
        }

        foreach (var id in d.Seller.Identifiers)
            Identifier(id, "BR-CL-10", sepaAllowed: true);
        foreach (var id in d.Buyer.Identifiers)
            Identifier(id, "BR-CL-10");
        foreach (var id in d.Payee?.Identifiers ?? [])
            Identifier(id, "BR-CL-10", sepaAllowed: true);
        Identifier(d.Seller.LegalRegistrationId, "BR-CL-11");
        Identifier(d.Buyer.LegalRegistrationId, "BR-CL-11");
        Identifier(d.Payee?.LegalRegistrationId, "BR-CL-11");
        Identifier(d.Delivery?.LocationId, "BR-CL-26");

        foreach (var address in new[] { d.Seller.Address, d.Buyer.Address, d.SellerTaxRepresentative?.Address, d.Delivery?.Address }.OfType<EInvoiceAddress>())
            if (Has(address.CountryCode))
                c.Check(EInvoiceCodeLists.Countries.Contains(address.CountryCode.Trim()), "BR-CL-14");

        foreach (var payment in d.PaymentInstructions)
            c.Check(EInvoiceCodeLists.PaymentMeans.Contains(payment.MeansCode.Trim()), "BR-CL-16");

        foreach (var row in d.VatBreakdown)
        {
            c.Check(EInvoiceCodeLists.VatCategories.Contains(row.Category.Trim()), "BR-CL-17");
            if (Has(row.ExemptionReasonCode))
                c.Check(EInvoiceCodeLists.Vatex.Contains(row.ExemptionReasonCode!.Trim().ToUpperInvariant()), "BR-CL-22");
        }

        foreach (var ac in d.AllowancesCharges)
        {
            if (Has(ac.VatCategory))
                c.Check(EInvoiceCodeLists.VatCategories.Contains(ac.VatCategory!.Trim()), "BR-CL-17");
            Reason(c, ac, null);
        }

        for (var i = 0; i < d.Lines.Count; i++)
        {
            var line = d.Lines[i];
            if (Has(line.ObjectId?.Scheme))
                c.Check(EInvoiceCodeLists.ObjectSchemes.Contains(line.ObjectId!.Scheme!.Trim()), "BR-CL-07", i);
            foreach (var classification in line.Classifications.Where(x => Has(x.Scheme)))
                c.Check(EInvoiceCodeLists.ItemClassificationSchemes.Contains(classification.Scheme!.Trim()), "BR-CL-13", i);
            if (Has(line.OriginCountry))
                c.Check(EInvoiceCodeLists.Countries.Contains(line.OriginCountry!.Trim()), "BR-CL-15", i);
            if (Has(line.VatCategory))
                c.Check(EInvoiceCodeLists.VatCategories.Contains(line.VatCategory.Trim()), "BR-CL-18", i);
            if (Has(line.StandardItemId?.Scheme))
                c.Check(EInvoiceCodeLists.Icd.Contains(line.StandardItemId!.Scheme!.Trim()), "BR-CL-21", i);
            if (Has(line.UnitCode))
                c.Check(EInvoiceCodeLists.Units.Contains(line.UnitCode.Trim()), "BR-CL-23", i);
            if (Has(line.BaseQuantityUnitCode))
                c.Check(EInvoiceCodeLists.Units.Contains(line.BaseQuantityUnitCode!.Trim()), "BR-CL-23", i);
            foreach (var ac in line.AllowancesCharges)
                Reason(c, ac, i);
        }

        foreach (var attachment in d.Attachments.Where(a => a.Content != null && Has(a.MimeCode)))
            c.Check(EInvoiceCodeLists.MimeCodes.Contains(attachment.MimeCode!.Trim()), "BR-CL-24");

        foreach (var address in new[] { d.Seller.ElectronicAddress, d.Buyer.ElectronicAddress }.OfType<EInvoiceId>())
            if (Has(address.Scheme))
                c.Check(EInvoiceCodeLists.Eas.Contains(address.Scheme!.Trim()), "BR-CL-25");
    }

    private static void Reason(EInvoiceCheckContext c, EInvoiceAllowanceCharge ac, int? line)
    {
        if (!Has(ac.ReasonCode))
            return;
        c.Check(ac.IsCharge ? EInvoiceCodeLists.ChargeReasons.Contains(ac.ReasonCode!.Trim()) : EInvoiceCodeLists.AllowanceReasons.Contains(ac.ReasonCode!.Trim()),
            ac.IsCharge ? "BR-CL-20" : "BR-CL-19", line);
    }
}
