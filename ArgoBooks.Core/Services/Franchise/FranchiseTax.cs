using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>One sales tax charged on a location's fees, such as the GST and the QST in Quebec.</summary>
public sealed record FeeTaxPart(string Name, decimal Rate);

/// <summary>The provinces and territories a franchise location can be in, their sales taxes, and the app's own Canadian tax codes a template's codes become.</summary>
public static partial class FranchiseTax
{
    /// <summary>Every province and territory by its two-letter code, in the order Canada Post lists them.</summary>
    public static readonly IReadOnlyList<string> Provinces = ["AB", "BC", "MB", "NB", "NL", "NS", "NT", "NU", "ON", "PE", "QC", "SK", "YT"];

    /// <summary>Each province's English name by its code.</summary>
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["AB"] = "Alberta", ["BC"] = "British Columbia", ["MB"] = "Manitoba", ["NB"] = "New Brunswick", ["NL"] = "Newfoundland and Labrador",
        ["NS"] = "Nova Scotia", ["NT"] = "Northwest Territories", ["NU"] = "Nunavut", ["ON"] = "Ontario", ["PE"] = "Prince Edward Island",
        ["QC"] = "Quebec", ["SK"] = "Saskatchewan", ["YT"] = "Yukon"
    };

    /// <summary>The two-letter code of a province written as its code or its English name, or null when it is neither.</summary>
    public static string? CodeOf(string? province)
    {
        if (string.IsNullOrWhiteSpace(province))
            return null;
        var text = province.Trim();
        if (Names.ContainsKey(text.ToUpperInvariant()))
            return text.ToUpperInvariant();
        return Names.FirstOrDefault(p => string.Equals(p.Value, text, StringComparison.OrdinalIgnoreCase) || text.Equals("Québec", StringComparison.OrdinalIgnoreCase) && p.Key == "QC").Key;
    }

    private static readonly HashSet<string> HstProvinces = ["ON", "NB", "NS", "NL", "PE"];

    /// <summary>The federal GST rate, which Quebec's QST is charged beside rather than on.</summary>
    public const decimal GstRate = 5m;

    public static bool IsHst(string province) => HstProvinces.Contains(province);

    /// <summary>The short name of the sales tax on a supply made in the province.</summary>
    public static string NameFor(string province) => province switch
    {
        "QC" => "GST and QST",
        _ when IsHst(province) => "HST",
        _ => "GST"
    };

    /// <summary>The taxes a fee pays at the template's rate for the province: HST or GST alone, or in Quebec the GST with the QST beside it.</summary>
    public static IReadOnlyList<FeeTaxPart> PartsFor(string province, decimal rate) =>
        province == "QC" && rate > GstRate
            ? [new FeeTaxPart("GST", GstRate), new FeeTaxPart("QST", rate - GstRate)]
            : [new FeeTaxPart(IsHst(province) ? "HST" : "GST", rate)];

    /// <summary>The app's Canadian codes a template code can become in the province, the usual one first.</summary>
    private static IReadOnlyList<string> CandidatesFor(string province) => province switch
    {
        "QC" => ["gst-qst", "gst", "qst"],
        "BC" => ["gst-pst-bc", "gst", "restaurant-meals-gst-bc"],
        "SK" => ["gst-pst-sk", "gst"],
        "MB" => ["gst-rst-mb", "gst"],
        _ when IsHst(province) => ["hst-" + province.ToLowerInvariant()],
        _ => ["gst"]
    };

    /// <summary>The app's own Canadian tax code with this rate in the province on the date, or null when none has it; a rate of nothing is the code for no tax.</summary>
    public static string? BuiltInCodeFor(string province, decimal rate, DateTime date, CompanyData? data = null)
    {
        if (rate == 0m)
            return "CA:none";
        var catalog = new TaxCodeCatalog(data ?? new CompanyData());
        return CandidatesFor(province).Select(id => "CA:" + id).FirstOrDefault(id => catalog.Resolve(id, date)?.Percent == rate);
    }

    /// <summary>The province's usual rate on a sale, from the app's Canadian rules, for a new template's standard code.</summary>
    public static decimal StandardRate(string province, DateTime date) =>
        new TaxCodeCatalog(new CompanyData()).Resolve("CA:" + CandidatesFor(province)[0], date)?.Percent ?? GstRate;

    /// <summary>The GST, HST or GST and QST on a franchise fee, which is charged where the franchise rights are used; PST, RST and the like never apply to them.</summary>
    public static decimal FeeRate(string province, DateTime date)
    {
        var catalog = new TaxCodeCatalog(new CompanyData());
        var id = province == "QC" ? "gst-qst" : IsHst(province) ? "hst-" + province.ToLowerInvariant() : "gst";
        return catalog.Resolve("CA:" + id, date)?.Percent ?? GstRate;
    }

    /// <summary>The template's tax code for an account at the location's province, as one of the app's Canadian codes, or null when the template gives no code.</summary>
    public static string? CodeForAccount(FranchiseTemplate template, FranchiseAccount account, string province, DateTime date)
    {
        if (account.TaxCode == null || template.TaxCodes.FirstOrDefault(c => c.Key == account.TaxCode) is not { } code
            || !code.Rates.TryGetValue(province, out var rate))
            return null;
        return BuiltInCodeFor(province, rate, date);
    }

    /// <summary>Whether the number is written as a GST/HST account number: nine digits of the business number, RT, and four digits.</summary>
    public static bool IsGstNumber(string? number) =>
        number != null && GstNumberPattern().IsMatch(number.Replace(" ", string.Empty).ToUpperInvariant());

    /// <summary>The number spaced the way the Canada Revenue Agency prints it, such as 81472 3390 RT0001.</summary>
    public static string FormatGstNumber(string number)
    {
        var plain = number.Replace(" ", string.Empty).ToUpperInvariant();
        return IsGstNumber(plain) ? $"{plain[..5]} {plain[5..9]} {plain[9..]}" : number.Trim();
    }

    [GeneratedRegex("^[0-9]{9}RT[0-9]{4}$")]
    private static partial Regex GstNumberPattern();
}
