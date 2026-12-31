using ArgoBooks.Core.EInvoicing.Model;
using static ArgoBooks.Core.EInvoicing.Checks.EInvoiceCheckContext;

namespace ArgoBooks.Core.EInvoicing.Checks;

/// <summary>The rules of CIUS-RO 1.0.1, from the annex to OMF 4092/2022.</summary>
internal static class CiusRoRules
{
    /// <summary>ISO 3166-2:RO: the 41 counties and Bucharest.</summary>
    private static readonly HashSet<string> Subdivisions =
    [
        "RO-AB", "RO-AR", "RO-AG", "RO-BC", "RO-BH", "RO-BN", "RO-BT", "RO-BV", "RO-BR", "RO-B", "RO-BZ", "RO-CS", "RO-CL", "RO-CJ", "RO-CT", "RO-CV",
        "RO-DB", "RO-DJ", "RO-GL", "RO-GR", "RO-GJ", "RO-HR", "RO-HD", "RO-IL", "RO-IS", "RO-IF", "RO-MM", "RO-MH", "RO-MS", "RO-NT", "RO-OT", "RO-PH",
        "RO-SM", "RO-SJ", "RO-SB", "RO-SV", "RO-TR", "RO-TM", "RO-TL", "RO-VS", "RO-VL", "RO-VN"
    ];

    private static readonly HashSet<string> Sectors = ["SECTOR1", "SECTOR2", "SECTOR3", "SECTOR4", "SECTOR5", "SECTOR6"];

    public static void Run(EInvoiceCheckContext c)
    {
        var d = c.Document;
        if (d.Source != null)
            c.Check(d.Specification?.Trim() == EInvoiceProfiles.CiusRoId, "BR-RO-001");
        c.Check(d.Number.Any(char.IsDigit), "BR-RO-010");
        c.Check(d.TypeCode.Trim() is "380" or "389" or "384" or "381" or "751", "BR-RO-020");
        if (d.Currency.Trim() != "RON")
            c.Check(d.TaxCurrency?.Trim() == "RON", "BR-RO-030");
        if (Has(d.TaxPointDateCode))
            c.Check(d.TaxPointDateCode!.Trim() is "3" or "35" or "432", "BR-RO-040");
        c.Check(Has(d.Seller.VatId) || Has(d.Seller.TaxRegistrationId) || Has(d.SellerTaxRepresentative?.VatId), "BR-RO-065");

        Address(c, d.Seller.Address, EInvoiceFields.Company("Address"), EInvoiceFields.Company("Subdivision"));
        Address(c, d.Buyer.Address, EInvoiceFields.Customer("Address"), EInvoiceFields.Customer("Subdivision"));
        c.Check(Has(d.Buyer.LegalRegistrationId?.Value) || Has(d.Buyer.VatId), "BR-RO-120");

        if (d.SellerTaxRepresentative is { } rep)
        {
            c.Check(Has(rep.Address.Line1), "BR-RO-140");
            c.Check(Has(rep.Address.City), "BR-RO-150");
            if (rep.Address.Subdivision?.Trim() == "RO-B")
                c.Check(IsSector(rep.Address.City), "BR-RO-160");
            if (rep.Address.CountryCode == "RO")
                c.Check(Subdivisions.Contains(rep.Address.Subdivision?.Trim() ?? string.Empty), "BR-RO-170");
        }

        if (d.Delivery?.Address is { } deliverTo)
        {
            c.Check(Has(deliverTo.Line1), "BR-RO-180");
            c.Check(Has(deliverTo.City) && (deliverTo.Subdivision?.Trim() != "RO-B" || IsSector(deliverTo.City)), "BR-RO-200");
            if (deliverTo.CountryCode == "RO")
                c.Check(Subdivisions.Contains(deliverTo.Subdivision?.Trim() ?? string.Empty), "BR-RO-210");
        }

        c.Check(d.Attachments.Sum(a => (long)(a.Content?.Length ?? 0)) <= 3L * 1024 * 1024, "BR-RO-230");
        c.Check(d.Notes.Count <= 20, "BR-RO-A020");
        c.Check(d.Attachments.Count <= 50 && d.Lines.All(l => l.Attributes.Count <= 50), "BR-RO-A050");
        c.Check(d.PrecedingInvoices.Count <= 500, "BR-RO-A500");
        Lengths(c);
        Decimals(c);
    }

    private static void Address(EInvoiceCheckContext c, EInvoiceAddress address, Records.EInvoiceFieldRef field, Records.EInvoiceFieldRef subdivision)
    {
        c.Check(Has(address.Line1), "BR-RO-080", field: field);
        c.Check(Has(address.City), "BR-RO-090", field: field);
        if (address.Subdivision?.Trim() == "RO-B")
            c.Check(IsSector(address.City), "BR-RO-100", field: field);
        if (address.CountryCode == "RO")
            c.Check(Subdivisions.Contains(address.Subdivision?.Trim() ?? string.Empty), "BR-RO-110", field: subdivision);
    }

    private static bool IsSector(string? city) => city != null && Sectors.Contains(city.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant());

    private static void Lengths(EInvoiceCheckContext c)
    {
        var d = c.Document;
        void Max(string code, int max, params string?[] values)
        {
            foreach (var value in values)
                c.Check(value == null || value.Length <= max, code);
        }

        var addresses = new[] { d.Seller.Address, d.Buyer.Address, d.SellerTaxRepresentative?.Address, d.Delivery?.Address }.OfType<EInvoiceAddress>().ToList();
        Max("BR-RO-L020", 20, [.. addresses.Select(a => a.PostCode)]);
        Max("BR-RO-L050", 50, [.. addresses.Select(a => a.City), .. d.Lines.SelectMany(l => l.Attributes).Select(a => a.Name)]);
        Max("BR-RO-L100", 100,
        [
            d.BuyerAccountingReference, .. addresses.SelectMany(a => new[] { a.Line2, a.Line3 }), d.Seller.Contact?.Name, d.Seller.Contact?.Phone,
            d.Seller.Contact?.Email, d.Buyer.Contact?.Name, d.Buyer.Contact?.Phone, d.Buyer.Contact?.Email,
            .. d.PaymentInstructions.Select(p => p.MeansText), .. d.AllowancesCharges.Select(a => a.Reason), .. d.VatBreakdown.Select(v => v.ExemptionReason),
            .. d.Attachments.Select(a => a.Description), .. d.Lines.Select(l => l.AccountingCost), .. d.Lines.SelectMany(l => l.AllowancesCharges).Select(a => a.Reason),
            .. d.Lines.Select(l => l.Name), .. d.Lines.SelectMany(l => l.Attributes).Select(a => a.Value)
        ]);
        Max("BR-RO-L140", 140, [.. d.PaymentInstructions.Select(p => p.RemittanceInformation)]);
        Max("BR-RO-L150", 150, [.. addresses.Select(a => a.Line1)]);
        Max("BR-RO-L200", 200,
        [
            d.Seller.Name, d.Seller.TradingName, d.Buyer.Name, d.Buyer.TradingName, d.Payee?.Name, d.SellerTaxRepresentative?.Name, d.Delivery?.PartyName,
            .. d.PaymentInstructions.SelectMany(p => p.CreditTransfers).Select(t => t.AccountName), .. d.Attachments.Select(a => a.ExternalUri),
            .. d.Attachments.Select(a => a.FileName), .. d.Lines.Select(l => l.Description), d.Number, d.ContractReference, d.OrderReference,
            d.SalesOrderReference, .. d.PrecedingInvoices.Select(p => p.Number), .. d.Attachments.Select(a => a.Id)
        ]);
        Max("BR-RO-L300", 300, [d.PaymentTerms, .. d.Notes.Select(n => n.Text), .. d.Lines.Select(l => l.Note)]);
        Max("BR-RO-L1000", 1000, d.Seller.AdditionalLegalInfo);
    }

    private static void Decimals(EInvoiceCheckContext c)
    {
        var d = c.Document;
        var t = d.Totals;
        decimal?[] amounts =
        [
            .. d.AllowancesCharges.SelectMany(a => new[] { (decimal?)a.Amount, a.BaseAmount }), t.LineNetTotal, t.AllowanceTotal, t.ChargeTotal, t.TaxExclusive,
            t.TaxTotal, t.TaxTotalInTaxCurrency, t.TaxInclusive, t.Prepaid, t.Rounding, t.Payable, .. d.VatBreakdown.SelectMany(v => new[] { (decimal?)v.TaxableAmount, v.TaxAmount }),
            .. d.Lines.Select(l => (decimal?)l.NetAmount), .. d.Lines.SelectMany(l => l.AllowancesCharges).SelectMany(a => new[] { (decimal?)a.Amount, a.BaseAmount })
        ];
        c.Check(amounts.All(a => a == null || En16931Rules.Decimals(a.Value) <= 2), "BR-RO-Z2");
    }
}

/// <summary>The rules of HR-CIUS 2025 and its Croatian extension, from the Tax Administration's Schematron of 21 December 2026.</summary>
internal static class HrCiusRules
{
    private static readonly DateOnly Earliest = new(1900, 1, 1);
    private static readonly DateOnly Latest = new(2100, 1, 1);

    public static void Run(EInvoiceCheckContext c)
    {
        var d = c.Document;
        var croatia = d.Country.Croatia;

        c.Check(!d.Number.Any(char.IsWhiteSpace), "HR-BR-1");
        c.Check(d.IssueTime != null, "HR-BR-2");
        if ((c.IsCreditNote ? -d.Totals.Payable : d.Totals.Payable) > 0)
            c.Check(d.DueDate != null, "HR-BR-4");
        if (d.Source != null)
            c.Check(d.Specification?.Trim() == EInvoiceProfiles.HrCiusId, "HR-BR-5");
        foreach (var preceding in d.PrecedingInvoices)
        {
            c.Check(preceding.IssueDate != null, "HR-BR-6");
            InRange(c, preceding.IssueDate, "HR-BR-45");
        }

        c.Check(d.Seller.ElectronicAddress is { } seller && Has(seller.Value), "HR-BR-7");
        c.Check(d.Buyer.ElectronicAddress is { } buyer && Has(buyer.Value), "HR-BR-10");
        c.Check(croatia != null && IsOib(croatia.OperatorOib), "HR-BR-9");
        c.Check(croatia != null && Has(croatia.OperatorMark), "HR-BR-37");

        var process = d.BusinessProcess ?? croatia?.ProcessType ?? "P1";
        c.Check(IsProcess(process), "HR-BR-34");
        c.Check(process.Length <= 200, "HR-BR-42");
        c.Check(d.ContractReference is not { Length: > 1024 }, "HR-BR-43");

        c.Check(d.IssueDate >= new DateOnly(2026, 1, 1) && d.IssueDate < Latest, "HR-BR-40");
        InRange(c, d.DueDate, "HR-BR-41");
        InRange(c, d.Delivery?.Date, "HR-BR-44");
        InRange(c, d.TaxPointDate, "HR-BR-48");
        InRange(c, d.InvoicePeriod?.Start, "HR-BR-49");
        InRange(c, d.InvoicePeriod?.End, "HR-BR-50");

        Oib(c, d.Seller, EInvoiceFields.Settings("SalesTaxRegistrations"));
        Oib(c, d.Buyer, EInvoiceFields.Customer("TaxNumber"));
        if (d.SellerTaxRepresentative is { } rep)
            Oib(c, rep, null);

        var buyerVat = Has(d.Buyer.VatId);
        bool NeedsBuyerVat(string? category) => category?.Trim() is "S" or "Z" or "E" or "AE";
        string Prefix(string category) => category.Trim() == "AE" ? "HR-BR-AE" : "HR-BR-" + category.Trim();

        var exemptions = d.VatBreakdown.Where(v => Has(v.ExemptionReason) || Has(v.ExemptionReasonCode)).Select(v => v.Category.Trim()).ToHashSet();
        var skipsKpd = d.TypeCode.Trim() == EInvoiceTypeCodes.Prepayment || c.IsCreditNote;
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var line = d.Lines[i];
            var category = line.VatCategory.Trim();
            if (NeedsBuyerVat(category))
                c.Check(buyerVat, Prefix(category) + "-1", i);
            if (category is "E" or "O")
            {
                c.Check(Has(line.VatCategoryName), "HR-BR-16", i);
                c.Check(exemptions.Contains(category), "HR-BR-36", i);
            }

            if (line.BaseQuantity is { } q)
                c.Check(q > 0, "HR-BR-20", i);
            if (Has(line.BaseQuantityUnitCode))
                c.Check(line.BaseQuantityUnitCode!.Trim() == line.UnitCode.Trim(), "HR-BR-21", i);
            if (!skipsKpd)
                c.Check(line.Classifications.Any(x => x.Scheme == "CG" && Has(x.Value)), "HR-BR-25", i);
            c.Check(line.Name.Length < 1024, "HR-BR-46", i);
            c.Check(line.Description is not { Length: >= 4096 }, "HR-BR-47", i);
            InRange(c, line.Period?.Start, "HR-BR-51", i);
            InRange(c, line.Period?.End, "HR-BR-52", i);

            decimal?[] precise = [line.NetPrice, line.GrossPrice, line.PriceDiscount, line.VatRate, line.Quantity, line.BaseQuantity];
            c.Check(precise.All(Fits), "HR-BR-56", i);
        }

        foreach (var ac in d.AllowancesCharges)
        {
            var category = ac.VatCategory?.Trim() ?? string.Empty;
            if (NeedsBuyerVat(category))
                c.Check(buyerVat, Prefix(category) + (ac.IsCharge ? "-3" : "-2"));
            if (ac.IsCharge && category is "E" or "O")
            {
                c.Check(Has(ac.VatCategoryName), "HR-BR-11");
                c.Check(exemptions.Contains(category), "HR-BR-13");
            }

            c.Check(Fits(ac.VatRate), "HR-BR-56");
        }

        c.Check(d.VatBreakdown.All(v => Fits(v.Rate)), "HR-BR-56");
    }

    private static void InRange(EInvoiceCheckContext c, DateOnly? date, string code, int? line = null)
    {
        if (date is { } value)
            c.Check(value > Earliest && value < Latest, code, line);
    }

    private static void Oib(EInvoiceCheckContext c, EInvoiceParty party, Records.EInvoiceFieldRef? field)
    {
        if (party.Address.CountryCode != "HR")
            return;
        if (Has(party.VatId))
            c.Check(IsOib(party.VatId), "HR-BR-53", field: field);
        if (Has(party.TaxRegistrationId))
            c.Check(IsOib(party.TaxRegistrationId), "HR-BR-53", field: field);
    }

    private static bool Fits(decimal? value)
    {
        if (value is not { } v)
            return true;
        var text = v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return text.Length <= 30 && En16931Rules.Decimals(v) <= 10;
    }

    private static bool IsProcess(string process)
    {
        var p = process.Trim();
        if (p.StartsWith("P99:", StringComparison.Ordinal))
            return true;
        return p.Length is 2 or 3 && p[0] == 'P' && int.TryParse(p[1..], out var n) && n is >= 1 and <= 12 && !p[1..].StartsWith('0');
    }

    /// <summary>Whether an OIB, with or without its HR prefix, passes the ISO 7064 MOD 11,10 check the Croatian Schematron uses.</summary>
    internal static bool IsOib(string? value)
    {
        var oib = value?.Trim() ?? string.Empty;
        if (oib.StartsWith("HR", StringComparison.Ordinal))
            oib = oib[2..];
        if (oib.Length != 11 || !oib.All(char.IsAsciiDigit))
            return false;

        var carry = 10;
        for (var i = 0; i < 10; i++)
        {
            var sum = (oib[i] - '0' + carry) % 10;
            carry = sum == 0 ? 9 : sum * 2 % 11;
        }

        var check = 11 - carry == 10 ? 0 : 11 - carry;
        return check == oib[10] - '0';
    }
}
