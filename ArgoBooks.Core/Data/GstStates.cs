namespace ArgoBooks.Core.Data;

/// <summary>An Indian state or union territory with the two-digit code GST uses for it, which starts every GSTIN.</summary>
/// <param name="Code">The GST state code, such as "27".</param>
/// <param name="Name">The English name, as <see cref="RegionCodes"/> spells it.</param>
/// <param name="IsoCode">The ISO 3166-2:IN code <see cref="RegionCodes"/> stores, or null for the codes that name no state.</param>
public sealed record GstState(string Code, string Name, string? IsoCode)
{
    /// <summary>How every India state list shows it: "Maharashtra (27)".</summary>
    public string Label => $"{Name} ({Code})";

    /// <summary>How GST returns write a place of supply: "27-Maharashtra".</summary>
    public string PlaceOfSupply => $"{Code}-{Name}";
}

/// <summary>The GST state codes, and the state a GSTIN or an ISO code belongs to.</summary>
public static class GstStates
{
    /// <summary>The place of supply for an export.</summary>
    public const string OtherCountryCode = "96";

    /// <summary>The place of supply for a supply to India's offshore areas.</summary>
    public const string OtherTerritoryCode = "97";

    /// <summary>The code that starts the GSTIN of an overseas online service provider, which registers once for all of India rather than in a state.</summary>
    public const string CentreJurisdictionCode = "99";

    /// <summary>Every code GST uses for a place of supply, in code order.</summary>
    public static IReadOnlyList<GstState> All { get; } =
    [
        new("01", "Jammu and Kashmir", "JK"),
        new("02", "Himachal Pradesh", "HP"),
        new("03", "Punjab", "PB"),
        new("04", "Chandigarh", "CH"),
        new("05", "Uttarakhand", "UK"),
        new("06", "Haryana", "HR"),
        new("07", "Delhi", "DL"),
        new("08", "Rajasthan", "RJ"),
        new("09", "Uttar Pradesh", "UP"),
        new("10", "Bihar", "BR"),
        new("11", "Sikkim", "SK"),
        new("12", "Arunachal Pradesh", "AR"),
        new("13", "Nagaland", "NL"),
        new("14", "Manipur", "MN"),
        new("15", "Mizoram", "MZ"),
        new("16", "Tripura", "TR"),
        new("17", "Meghalaya", "ML"),
        new("18", "Assam", "AS"),
        new("19", "West Bengal", "WB"),
        new("20", "Jharkhand", "JH"),
        new("21", "Odisha", "OD"),
        new("22", "Chhattisgarh", "CG"),
        new("23", "Madhya Pradesh", "MP"),
        new("24", "Gujarat", "GJ"),
        new("26", "Dadra and Nagar Haveli and Daman and Diu", "DH"),
        new("27", "Maharashtra", "MH"),
        new("29", "Karnataka", "KA"),
        new("30", "Goa", "GA"),
        new("31", "Lakshadweep", "LD"),
        new("32", "Kerala", "KL"),
        new("33", "Tamil Nadu", "TN"),
        new("34", "Puducherry", "PY"),
        new("35", "Andaman and Nicobar Islands", "AN"),
        new("36", "Telangana", "TS"),
        new("37", "Andhra Pradesh", "AP"),
        new("38", "Ladakh", "LA"),
        new(OtherCountryCode, "Other Country", null),
        new(OtherTerritoryCode, "Other Territory", null),
    ];

    /// <summary>The states and union territories alone, without the export and offshore codes, for a customer's or employee's state.</summary>
    public static IReadOnlyList<GstState> States { get; } = All.Where(s => s.IsoCode != null).ToList();

    /// <summary>The state with this GST code, or null.</summary>
    public static GstState? ByCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;
        var trimmed = code.Trim().PadLeft(2, '0');
        return All.FirstOrDefault(s => s.Code == trimmed);
    }

    /// <summary>The state a region names, as an ISO code such as "MH" or a name such as "Maharashtra", or null.</summary>
    public static GstState? ForRegion(string? region)
    {
        var iso = RegionCodes.Known("IN", region);
        return iso == null ? null : All.FirstOrDefault(s => s.IsoCode == iso);
    }

    /// <summary>The state a GSTIN is registered in, from its first two digits, or null when they name none.</summary>
    public static GstState? ForGstin(string? gstin)
    {
        var trimmed = gstin?.Trim() ?? "";
        if (trimmed.Length < 2 || !char.IsAsciiDigit(trimmed[0]) || !char.IsAsciiDigit(trimmed[1]))
            return null;
        var state = ByCode(trimmed[..2]);
        // No one registers in a foreign country, so 96 only ever names a place of supply.
        return state?.Code == OtherCountryCode ? null : state;
    }
}
