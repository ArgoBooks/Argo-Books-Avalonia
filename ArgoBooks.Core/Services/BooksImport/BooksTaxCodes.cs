namespace ArgoBooks.Core.Services.BooksImport;

/// <summary>Matches the tax rate names Xero writes and the codes MYOB writes to Argo Books' codes for Australia, New Zealand and the UK, from their published lists (docs/sources/xero-import, docs/sources/myob-import).</summary>
public static class BooksTaxCodes
{
    private static readonly Dictionary<string, Dictionary<string, string>> Xero = new(StringComparer.Ordinal)
    {
        ["AU"] = Codes("AU",
            ("GST on Income", "gst"), ("OUTPUT", "gst"),
            ("GST on Expenses", "gst"), ("INPUT", "gst"),
            ("GST Free Income", "gst-free"), ("EXEMPTOUTPUT", "gst-free"),
            ("GST Free Expenses", "gst-free"), ("EXEMPTEXPENSES", "gst-free"),
            ("GST on Capital", "gst"), ("CAPEXINPUT", "gst"),
            ("GST Free Capital", "gst-free"), ("EXEMPTCAPITAL", "gst-free"),
            ("GST Free Exports", "export"), ("EXEMPTEXPORT", "export"),
            ("Input Taxed", "input-taxed"), ("INPUTTAXED", "input-taxed"),
            ("BAS Excluded", "none"), ("BASEXCLUDED", "none")),
        ["NZ"] = Codes("NZ",
            ("15% GST on Income", "gst"), ("GST on Income", "gst"), ("OUTPUT2", "gst"),
            ("15% GST on Expenses", "gst"), ("GST on Expenses", "gst"), ("INPUT2", "gst"),
            ("Zero Rated", "zero"), ("ZERORATED", "zero"),
            ("No GST", "none"), ("NONE", "none")),
        ["GB"] = Codes("GB",
            ("20% (VAT on Income)", "standard"), ("OUTPUT2", "standard"),
            ("20% (VAT on Expenses)", "standard"), ("INPUT2", "standard"),
            ("5% (VAT on Income)", "reduced"), ("RROUTPUT", "reduced"),
            ("5% (VAT on Expenses)", "reduced"), ("RRINPUT", "reduced"),
            ("20% (VAT on Capital Purchases)", "standard"), ("CAPEXINPUT2", "standard"),
            ("20% (VAT on Capital Sales)", "standard"), ("CAPEXOUTPUT2", "standard"),
            ("Zero Rated Income", "zero"), ("ZERORATEDOUTPUT", "zero"),
            ("Zero Rated Expenses", "zero"), ("ZERORATEDINPUT", "zero"),
            ("Exempt Income", "exempt"), ("EXEMPTOUTPUT", "exempt"),
            ("Exempt Expenses", "exempt"), ("EXEMPTINPUT", "exempt"),
            ("Zero Rated EC Goods Income", "export"), ("ECZROUTPUT", "export"),
            ("Zero Rated EC Services", "outside-scope-services"), ("ECZROUTPUTSERVICES", "outside-scope-services"),
            ("EC Acquisitions (20%)", "reverse-charge-purchase"), ("ECACQUISITIONS", "reverse-charge-purchase"),
            ("Reverse Charge Expenses (20%)", "reverse-charge-purchase"), ("REVERSECHARGES", "reverse-charge-purchase"),
            ("Domestic Reverse Charge @ 20% (VAT on Income)", "construction-reverse-charge-sale"),
            ("Domestic Reverse Charge @ 5% (VAT on Income)", "construction-reverse-charge-sale"),
            ("Domestic Reverse Charge @ 20% (VAT on Expenses)", "construction-reverse-charge-purchase"),
            ("Domestic Reverse Charge @ 5% (VAT on Expenses)", "construction-reverse-charge-purchase-reduced"),
            ("No VAT", "none"), ("NONE", "none"))
    };

    private static readonly Dictionary<string, Dictionary<string, string>> Myob = new(StringComparer.Ordinal)
    {
        ["AU"] = Codes("AU",
            ("GST", "gst"), ("CAP", "gst"), ("FRE", "gst-free"), ("GNR", "gst-free"), ("EXP", "export"),
            ("INP", "input-taxed"), ("ITS", "input-taxed"), ("N-T", "none")),
        ["NZ"] = Codes("NZ",
            ("S15", "gst"), ("S", "gst"), ("GST", "gst"), ("Z", "zero"), ("E", "exempt"), ("N-T", "none"))
    };

    /// <summary>The countries whose codes are matched for a program.</summary>
    public static bool Covers(BooksSource source, string? countryCode) =>
        countryCode != null && (source == BooksSource.Xero ? Xero : Myob).ContainsKey(countryCode);

    /// <summary>The Argo Books code id for a program's tax rate, such as AU:gst, or null when there is no match and the tax comes from the amounts instead.</summary>
    public static string? Match(BooksSource source, string? countryCode, string? sourceCode, IReadOnlyDictionary<string, decimal>? rates = null)
    {
        if (countryCode == null || string.IsNullOrWhiteSpace(sourceCode))
            return null;

        var table = source == BooksSource.Xero ? Xero : Myob;
        if (!table.TryGetValue(countryCode, out var codes))
            return null;

        if (codes.TryGetValue(Key(sourceCode), out var id))
            return id;

        // A rate at the country's standard percentage is the standard code whatever the file calls it.
        if (rates != null && rates.TryGetValue(sourceCode.Trim(), out var rate) && StandardRate.TryGetValue(countryCode, out var standard) && rate == standard.Rate)
            return standard.Id;
        return null;
    }

    /// <summary>Every Argo Books code a program's rates are matched to in a country.</summary>
    internal static IEnumerable<string> MatchedIds(BooksSource source, string countryCode) =>
        (source == BooksSource.Xero ? Xero : Myob).TryGetValue(countryCode, out var codes) ? codes.Values.Distinct() : [];

    private static readonly Dictionary<string, (decimal Rate, string Id)> StandardRate = new(StringComparer.Ordinal)
    {
        ["AU"] = (10m, "AU:gst"),
        ["NZ"] = (15m, "NZ:gst"),
        ["GB"] = (20m, "GB:standard")
    };

    private static Dictionary<string, string> Codes(string country, params (string Name, string Id)[] codes)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, id) in codes)
            map.TryAdd(Key(name), country + ":" + id);
        return map;
    }

    /// <summary>A rate's name as it is compared: brackets, spaces and case left out, since Xero writes some names both with and without brackets.</summary>
    private static string Key(string name) =>
        new string(name.Where(c => char.IsLetterOrDigit(c) || c is '%' or '.' or '@' or '-').ToArray()).ToUpperInvariant();
}
