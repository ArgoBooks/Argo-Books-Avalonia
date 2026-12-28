namespace ArgoBooks.Core.Data;

/// <summary>A unit GST returns, e-invoices and e-way bills count goods in, such as NOS for numbers.</summary>
/// <param name="Code">The three-letter unit quantity code (UQC).</param>
public sealed record GstUnit(string Code)
{
    /// <summary>The unit's plain English name, such as "Numbers".</summary>
    public string Name => GstUnits.NameOf(Code);
}

/// <summary>The unit quantity codes (UQC) GST accepts, and the one that fits each of the app's stock units.</summary>
public static class GstUnits
{
    /// <summary>The code for goods whose unit is not on the list.</summary>
    public const string Others = "OTH";

    /// <summary>What GSTR-1's HSN summary gives as the unit of a service, which has none.</summary>
    public const string ForServices = "NA";

    /// <summary>Whether this list has been compared with the master sheet in GSTN's offline tool, which it has not yet.</summary>
    public const bool IsCheckedAtSource = false;

    /// <summary>Every code, in the alphabetical order GSTN lists them.</summary>
    public static IReadOnlyList<GstUnit> All { get; } =
    [
        new("BAG"), new("BAL"), new("BDL"), new("BKL"), new("BOU"), new("BOX"), new("BTL"), new("BUN"), new("CAN"),
        new("CBM"), new("CCM"), new("CMS"), new("CTN"), new("DOZ"), new("DRM"), new("GGK"), new("GMS"), new("GRS"),
        new("GYD"), new("KGS"), new("KLR"), new("KME"), new("LTR"), new("MLT"), new("MTR"), new("MTS"), new("NOS"),
        new("OTH"), new("PAC"), new("PCS"), new("PRS"), new("QTL"), new("ROL"), new("SET"), new("SQF"), new("SQM"),
        new("SQY"), new("TBS"), new("TGM"), new("THD"), new("TON"), new("TUB"), new("UGS"), new("UNT"), new("YDS"),
    ];

    /// <summary>The unit with this code, in any letter case, or null when GST has no such code.</summary>
    public static GstUnit? ByCode(string? code)
    {
        var wanted = code?.Trim().ToUpperInvariant();
        return All.FirstOrDefault(u => u.Code == wanted);
    }

    /// <summary>The plain English name of a code, or the code itself when GST has no such code.</summary>
    public static string NameOf(string code) => code switch
    {
        "BAG" => "Bags",
        "BAL" => "Bales",
        "BDL" => "Bundles",
        "BKL" => "Buckles",
        "BOU" => "Billions of units",
        "BOX" => "Boxes",
        "BTL" => "Bottles",
        "BUN" => "Bunches",
        "CAN" => "Cans",
        "CBM" => "Cubic metres",
        "CCM" => "Cubic centimetres",
        "CMS" => "Centimetres",
        "CTN" => "Cartons",
        "DOZ" => "Dozens",
        "DRM" => "Drums",
        "GGK" => "Great gross",
        "GMS" => "Grams",
        "GRS" => "Gross",
        "GYD" => "Gross yards",
        "KGS" => "Kilograms",
        "KLR" => "Kilolitres",
        "KME" => "Kilometres",
        "LTR" => "Litres",
        "MLT" => "Millilitres",
        "MTR" => "Metres",
        "MTS" => "Metric tons",
        "NOS" => "Numbers",
        "OTH" => "Others",
        "PAC" => "Packs",
        "PCS" => "Pieces",
        "PRS" => "Pairs",
        "QTL" => "Quintals",
        "ROL" => "Rolls",
        "SET" => "Sets",
        "SQF" => "Square feet",
        "SQM" => "Square metres",
        "SQY" => "Square yards",
        "TBS" => "Tablets",
        "TGM" => "Ten gross",
        "THD" => "Thousands",
        "TON" => "Tonnes",
        "TUB" => "Tubes",
        "UGS" => "US gallons",
        "UNT" => "Units",
        "YDS" => "Yards",
        _ => code
    };

    /// <summary>The code for one of the app's stock units, so kg gives KGS; a unit GST has no code for, such as hours, gives OTH.</summary>
    public static string ForStockUnit(string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit))
            return "NOS";
        if (ByCode(unit) is { } code)
            return code.Code;

        return unit.Trim().ToLowerInvariant() switch
        {
            "each" => "NOS",
            "kg" => "KGS",
            "g" => "GMS",
            "l" => "LTR",
            "ml" => "MLT",
            "gal" => "UGS",
            "m" => "MTR",
            "cm" => "CMS",
            "box" => "BOX",
            "pack" => "PAC",
            _ => Others
        };
    }
}
