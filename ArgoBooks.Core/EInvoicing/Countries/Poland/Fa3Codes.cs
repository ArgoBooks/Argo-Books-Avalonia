using System.Globalization;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Poland;

/// <summary>FA(3)'s own codes: the P_12 rate a VAT category takes, the P_13 and P_14 fields each rate is summed in, and payment forms.</summary>
public static class Fa3Codes
{
    public const string Namespace = "http://crd.gov.pl/wzor/2025/06/25/13775/";
    public const string TypesNamespace = "http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/01/05/eD/DefinicjeTypy/";
    public const string SystemCode = "FA (3)";
    public const string SchemaVersion = "1-0E";

    /// <summary>The P_12 a line takes when its tax code names none: the rate for taxed supplies, else the category's usual code.</summary>
    public static string RateFor(string category, decimal? rate) => category switch
    {
        EInvoiceVatCategories.Standard => (rate ?? 0m).ToString("0.##", CultureInfo.InvariantCulture),
        EInvoiceVatCategories.Zero => "0 KR",
        EInvoiceVatCategories.IntraCommunity => "0 WDT",
        EInvoiceVatCategories.Export => "0 EX",
        EInvoiceVatCategories.Exempt => "zw",
        EInvoiceVatCategories.ReverseCharge => "oo",
        _ => "np I"
    };

    /// <summary>The suffix of the P_13_x and P_14_x pair a P_12 rate is summed in; P_13_6_x to P_13_11 carry no VAT.</summary>
    public static string FieldFor(string p12) => p12 switch
    {
        "23" or "22" => "1",
        "8" or "7" => "2",
        "5" => "3",
        "4" or "3" => "4",
        "0 KR" => "6_1",
        "0 WDT" => "6_2",
        "0 EX" => "6_3",
        "zw" => "7",
        "np I" => "8",
        "np II" => "9",
        "oo" => "10",
        _ => "1"
    };

    /// <summary>The fields in the order the schema lists them.</summary>
    public static readonly string[] FieldOrder = ["1", "2", "3", "4", "5", "6_1", "6_2", "6_3", "7", "8", "9", "10", "11"];

    /// <summary>Whether the field has a P_14 tax amount beside its P_13 net amount.</summary>
    public static bool HasTax(string field) => field is "1" or "2" or "3" or "4";

    /// <summary>The VAT category and rate a P_12 code stands for, when a supplier's file is read.</summary>
    public static (string Category, decimal? Rate) CategoryOf(string? p12)
    {
        var code = p12?.Trim() ?? string.Empty;
        if (decimal.TryParse(code, NumberStyles.Number, CultureInfo.InvariantCulture, out var rate))
            return (rate == 0 ? EInvoiceVatCategories.Zero : EInvoiceVatCategories.Standard, rate);
        return code switch
        {
            "0 KR" => (EInvoiceVatCategories.Zero, 0m),
            "0 WDT" => (EInvoiceVatCategories.IntraCommunity, 0m),
            "0 EX" => (EInvoiceVatCategories.Export, 0m),
            "zw" => (EInvoiceVatCategories.Exempt, 0m),
            "oo" => (EInvoiceVatCategories.ReverseCharge, 0m),
            "np I" or "np II" => (EInvoiceVatCategories.OutOfScope, null),
            _ => (EInvoiceVatCategories.Standard, null)
        };
    }

    /// <summary>FormaPlatnosci from the UNTDID 4461 payment means: 1 cash, 2 card, 6 transfer, 5 credit.</summary>
    public static string? PaymentForm(string? meansCode) => meansCode?.Trim() switch
    {
        "10" => "1",
        "48" or "54" or "55" => "2",
        "20" => "4",
        "30" or "31" or "42" or "58" or "59" or "49" => "6",
        "1" or "ZZZ" or null or "" => null,
        _ => "6"
    };

    /// <summary>The UNTDID 4461 code for a FormaPlatnosci, when a supplier's file is read.</summary>
    public static string MeansCodeOf(string? form) => form?.Trim() switch
    {
        "1" => "10",
        "2" => "48",
        "4" => "20",
        _ => "30"
    };

    /// <summary>The unit printed in P_8A for a UN/ECE Recommendation 20 code.</summary>
    public static string UnitName(string? unitCode) => unitCode?.Trim().ToUpperInvariant() switch
    {
        "C62" or "H87" or "EA" or "XPP" or null or "" => "szt.",
        "HUR" => "godz.",
        "DAY" => "dzień",
        "MON" => "mies.",
        "KGM" => "kg",
        "GRM" => "g",
        "MTR" => "m",
        "MTK" => "m2",
        "MTQ" => "m3",
        "LTR" => "l",
        "KWH" => "kWh",
        "TNE" => "t",
        "SET" => "kpl.",
        var other => other
    };

    /// <summary>The UN/ECE Recommendation 20 code for a P_8A unit, when a supplier's file is read: the reverse of <see cref="UnitName"/>, else one.</summary>
    public static string UnitCodeOf(string? unit)
    {
        var text = unit?.Trim() ?? string.Empty;
        return text.ToLowerInvariant() switch
        {
            "godz." => "HUR",
            "dzień" => "DAY",
            "mies." => "MON",
            "kg" => "KGM",
            "g" => "GRM",
            "m" => "MTR",
            "m2" => "MTK",
            "m3" => "MTQ",
            "l" => "LTR",
            "kwh" => "KWH",
            "t" => "TNE",
            "kpl." => "SET",
            _ => text.Length > 0 && text == text.ToUpperInvariant() && UnitCodes.IsRec20(text) ? text : UnitCodes.One
        };
    }
}
