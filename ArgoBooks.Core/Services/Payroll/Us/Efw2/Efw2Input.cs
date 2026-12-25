using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Payroll.Us.Efw2;

/// <summary>What keeps an address out of the SSA's files.</summary>
public enum Efw2AddressProblem
{
    None,
    State,
    Zip,
    Country,
}

/// <summary>The checks and conversions the SSA's files need on what the owner typed, so a file is never made from something the SSA would reject.</summary>
public static partial class Efw2Input
{
    // The IRS's "How EINs are assigned and valid EIN prefixes" page; Publication 42-007 refuses the rest.
    private static readonly HashSet<string> EinPrefixes =
    [
        "01", "02", "03", "04", "05", "06", "10", "11", "12", "13", "14", "15", "16", "20", "21", "22", "23", "24", "25", "26", "27",
        "30", "31", "32", "33", "34", "35", "36", "37", "38", "39", "40", "41", "42", "43", "44", "45", "46", "47", "48",
        "50", "51", "52", "53", "54", "55", "56", "57", "58", "59", "60", "61", "62", "63", "64", "65", "66", "67", "68",
        "71", "72", "73", "74", "75", "76", "77", "80", "81", "82", "83", "84", "85", "86", "87", "88",
        "90", "91", "92", "93", "94", "95", "98", "99",
    ];

    // Appendix F's territories and military post offices, which take a state abbreviation and no country code.
    private static readonly Dictionary<string, string> Territories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AS"] = "American Samoa",
        ["GU"] = "Guam",
        ["MP"] = "Northern Mariana Islands",
        ["PR"] = "Puerto Rico",
        ["VI"] = "Virgin Islands",
        ["AA"] = "Armed Forces Americas",
        ["AE"] = "Armed Forces Europe",
        ["AP"] = "Armed Forces Pacific",
    };

    // Appendix G's country codes, which are the IRS's own and often differ from the ISO codes the app keeps.
    private static readonly Dictionary<string, string> SsaCountryCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AF"] = "AF", ["AL"] = "AL", ["DZ"] = "AG", ["AD"] = "AN", ["AO"] = "AO", ["AG"] = "AC", ["AR"] = "AR", ["AM"] = "AM",
        ["AU"] = "AS", ["AT"] = "AU", ["AZ"] = "AJ", ["BS"] = "BF", ["BH"] = "BA", ["BD"] = "BG", ["BB"] = "BB", ["BY"] = "BO",
        ["BE"] = "BE", ["BZ"] = "BH", ["BJ"] = "BN", ["BT"] = "BT", ["BO"] = "BL", ["BA"] = "BK", ["BW"] = "BC", ["BR"] = "BR",
        ["BN"] = "BX", ["BG"] = "BU", ["BF"] = "UV", ["BI"] = "BY", ["CV"] = "CV", ["KH"] = "CB", ["CM"] = "CM", ["CA"] = "CA",
        ["CF"] = "CT", ["TD"] = "CD", ["CL"] = "CI", ["CN"] = "CH", ["CO"] = "CO", ["KM"] = "CN", ["CR"] = "CS", ["HR"] = "HR",
        ["CU"] = "CU", ["CY"] = "CY", ["CZ"] = "EZ", ["DK"] = "DA", ["DJ"] = "DJ", ["DM"] = "DO", ["DO"] = "DR", ["EC"] = "EC",
        ["EG"] = "EG", ["SV"] = "ES", ["GQ"] = "EK", ["ER"] = "ER", ["EE"] = "EN", ["SZ"] = "WZ", ["ET"] = "ET", ["FJ"] = "FJ",
        ["FI"] = "FI", ["FR"] = "FR", ["GA"] = "GB", ["GM"] = "GA", ["GE"] = "GG", ["DE"] = "GM", ["GH"] = "GH", ["GR"] = "GR",
        ["GD"] = "GJ", ["GT"] = "GT", ["GN"] = "GV", ["GW"] = "PU", ["GY"] = "GY", ["HT"] = "HA", ["HN"] = "HO", ["HU"] = "HU",
        ["IS"] = "IC", ["IN"] = "IN", ["ID"] = "ID", ["IR"] = "IR", ["IQ"] = "IZ", ["IE"] = "EI", ["IL"] = "IS", ["IT"] = "IT",
        ["CI"] = "IV", ["JM"] = "JM", ["JP"] = "JA", ["JO"] = "JO", ["KZ"] = "KZ", ["KE"] = "KE", ["KI"] = "KR", ["KW"] = "KU",
        ["KG"] = "KG", ["LA"] = "LA", ["LV"] = "LG", ["LB"] = "LE", ["LS"] = "LT", ["LR"] = "LI", ["LY"] = "LY", ["LI"] = "LS",
        ["LT"] = "LH", ["LU"] = "LU", ["MG"] = "MA", ["MW"] = "MI", ["MY"] = "MY", ["MV"] = "MV", ["ML"] = "ML", ["MT"] = "MT",
        ["MH"] = "RM", ["MR"] = "MR", ["MU"] = "MP", ["MX"] = "MX", ["FM"] = "FM", ["MD"] = "MD", ["MC"] = "MN", ["MN"] = "MG",
        ["ME"] = "MJ", ["MA"] = "MO", ["MZ"] = "MZ", ["MM"] = "BM", ["NA"] = "WA", ["NR"] = "NR", ["NP"] = "NP", ["NL"] = "NL",
        ["NZ"] = "NZ", ["NI"] = "NU", ["NE"] = "NG", ["NG"] = "NI", ["KP"] = "KN", ["MK"] = "MK", ["NO"] = "NO", ["OM"] = "MU",
        ["PK"] = "PK", ["PW"] = "PS", ["PA"] = "PM", ["PG"] = "PP", ["PY"] = "PA", ["PE"] = "PE", ["PH"] = "RP", ["PL"] = "PL",
        ["PT"] = "PO", ["QA"] = "QA", ["RO"] = "RO", ["RU"] = "RS", ["RW"] = "RW", ["KN"] = "SC", ["LC"] = "ST", ["VC"] = "VC",
        ["WS"] = "WS", ["SM"] = "SM", ["ST"] = "TP", ["SA"] = "SA", ["SN"] = "SG", ["RS"] = "RI", ["SC"] = "SE", ["SL"] = "SL",
        ["SG"] = "SN", ["SK"] = "LO", ["SI"] = "SI", ["SB"] = "BP", ["SO"] = "SO", ["ZA"] = "SF", ["KR"] = "KS", ["SS"] = "OD",
        ["ES"] = "SP", ["LK"] = "CE", ["SD"] = "SU", ["SR"] = "NS", ["SE"] = "SW", ["CH"] = "SZ", ["SY"] = "SY", ["TW"] = "TW",
        ["TJ"] = "TI", ["TZ"] = "TZ", ["TH"] = "TH", ["CD"] = "CG", ["CG"] = "CF", ["TL"] = "TT", ["TG"] = "TO", ["TO"] = "TN",
        ["TT"] = "TD", ["TN"] = "TS", ["TR"] = "TU", ["TM"] = "TX", ["TV"] = "TV", ["UG"] = "UG", ["UA"] = "UP", ["AE"] = "AE",
        ["GB"] = "UK", ["UY"] = "UY", ["UZ"] = "UZ", ["VU"] = "NH", ["VE"] = "VE", ["VN"] = "VM", ["EH"] = "WI", ["YE"] = "YM",
        ["ZM"] = "ZA", ["ZW"] = "ZI",
    };

    /// <summary>Whether an EIN is nine digits beginning with a prefix the IRS issues.</summary>
    public static bool IsValidEin(string? ein)
    {
        var digits = Efw2Fields.DigitsOf(ein);
        return digits.Length == 9 && EinPrefixes.Contains(digits[..2]);
    }

    /// <summary>The EIN's first two digits, which say whether the IRS could have issued it.</summary>
    public static string EinPrefix(string? ein) => Efw2Fields.DigitsOf(ein) is { Length: >= 2 } digits ? digits[..2] : string.Empty;

    /// <summary>Whether an e-mail address passes the SSA's rules in Publication 42-007 section 4.2.4 and fits the 40-character field.</summary>
    public static bool IsValidEmail(string? email)
    {
        var text = email?.Trim() ?? string.Empty;
        var at = text.IndexOf('@');
        if (text.Length is 0 or > 40 || at <= 0 || at != text.LastIndexOf('@') || at == text.Length - 1)
            return false;

        var local = text[..at];
        var domain = text[(at + 1)..];
        var lastDot = domain.LastIndexOf('.');
        return LocalPart().IsMatch(local)
               && DomainPart().IsMatch(domain)
               && lastDot > 0
               && domain[(lastDot + 1)..].Length >= 2
               && domain[(lastDot + 1)..].Any(char.IsAsciiLetter);
    }

    /// <summary>The phone number's digits and its extension's, split at a marker such as "ext" or "x", with a leading 1 dropped from an eleven-digit North American number.</summary>
    public static (string Number, string Extension) SplitPhone(string? phone)
    {
        var text = phone?.Trim() ?? string.Empty;
        var match = PhoneExtension().Match(text);
        var number = Efw2Fields.DigitsOf(match.Success ? text[..match.Index] : text);
        if (number.Length == 11 && number[0] == '1')
            number = number[1..];

        return (number, match.Success ? match.Groups[1].Value : string.Empty);
    }

    /// <summary>Whether a phone number fits the SSA's fields: ten to fifteen digits with the area code, and an extension of five digits or fewer.</summary>
    public static bool IsValidPhone(string? phone)
    {
        var (number, extension) = SplitPhone(phone);
        return number.Length is >= 10 and <= 15 && extension.Length <= 5;
    }

    /// <summary>The two-letter postal code of a state, territory or military post office given as its code or name, or null when it is none of these.</summary>
    public static string? StateCode(string? state)
    {
        var text = state?.Trim() ?? string.Empty;
        if (UsStates.CodeOf(text) is { } code)
            return code;
        if (Territories.ContainsKey(text))
            return text.ToUpperInvariant();
        return Territories.FirstOrDefault(t => string.Equals(t.Value, text, StringComparison.OrdinalIgnoreCase)).Key;
    }

    /// <summary>Whether an address is outside the United States: a country is given and it is not the United States.</summary>
    public static bool IsForeign(string? country) =>
        !string.IsNullOrWhiteSpace(country) && !CraFormat.IsUnitedStates(country);

    /// <summary>The Appendix G country code for a country given as its name or ISO code, or null when the list has none.</summary>
    public static string? CountryCode(string? country) =>
        Countries.Find(country) is { } found && SsaCountryCodes.TryGetValue(found.Code, out var code) ? code : null;

    /// <summary>What would keep an address out of the SSA's files; an address with nothing filled in has no problem when it is not required.</summary>
    public static Efw2AddressProblem AddressProblem(string? street, string? city, string? state, string? zip, string? country, bool required = false)
    {
        if (!required && new[] { street, city, state, zip }.All(string.IsNullOrWhiteSpace))
            return Efw2AddressProblem.None;

        if (IsForeign(country))
            return CountryCode(country) == null ? Efw2AddressProblem.Country : Efw2AddressProblem.None;

        if (StateCode(state) == null)
            return Efw2AddressProblem.State;

        return Efw2Fields.DigitsOf(zip).Length is 5 or 9 && !(zip ?? string.Empty).Any(char.IsAsciiLetter)
            ? Efw2AddressProblem.None
            : Efw2AddressProblem.Zip;
    }

    [GeneratedRegex(@"^[A-Za-z0-9~!#$%^&*_+{}|?'\-=/`]+(\.[A-Za-z0-9~!#$%^&*_+{}|?'\-=/`]+)*$")]
    private static partial Regex LocalPart();

    [GeneratedRegex(@"^[A-Za-z0-9]+(-+[A-Za-z0-9]+)*(\.[A-Za-z0-9]+(-+[A-Za-z0-9]+)*)+$")]
    private static partial Regex DomainPart();

    [GeneratedRegex(@"\s*(?:extension|ext\.?|x|#)\s*(\d+)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PhoneExtension();
}

/// <summary>An address in the fields the SSA's files give it: a suite or apartment in the location address, and a foreign address in the foreign fields with its country code.</summary>
internal sealed record Efw2Address(
    string Location,
    string Delivery,
    string City,
    string State,
    string Zip,
    string ZipExtension,
    string ForeignState,
    string ForeignPostalCode,
    string CountryCode)
{
    private const int FieldLength = 22;

    // USPS Publication 28's secondary unit designators that take a unit number after them.
    private static readonly HashSet<string> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        "APT", "APARTMENT", "BLDG", "BUILDING", "DEPT", "DEPARTMENT", "FL", "FLOOR", "HNGR", "HANGAR", "LOT", "RM", "ROOM",
        "SPC", "SPACE", "STE", "SUITE", "TRLR", "TRAILER", "UNIT", "OFC", "OFFICE",
    };

    // Words that open a line meant for the location address rather than the delivery address.
    private static readonly HashSet<string> Attention = new(StringComparer.OrdinalIgnoreCase) { "ATTN", "ATTN:", "ATTENTION", "C/O" };

    // USPS Publication 28's standard abbreviations for street suffixes, directions and unit designators, used only when a line is too long.
    private static readonly Dictionary<string, string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ALLEY"] = "ALY", ["AVENUE"] = "AVE", ["BOULEVARD"] = "BLVD", ["CAUSEWAY"] = "CSWY", ["CENTER"] = "CTR", ["CIRCLE"] = "CIR",
        ["COURT"] = "CT", ["COVE"] = "CV", ["CREEK"] = "CRK", ["CROSSING"] = "XING", ["DRIVE"] = "DR", ["ESTATES"] = "ESTS",
        ["EXPRESSWAY"] = "EXPY", ["FREEWAY"] = "FWY", ["GARDENS"] = "GDNS", ["GROVE"] = "GRV", ["HARBOR"] = "HBR", ["HEIGHTS"] = "HTS",
        ["HIGHWAY"] = "HWY", ["HILL"] = "HL", ["JUNCTION"] = "JCT", ["LAKE"] = "LK", ["LANE"] = "LN", ["MEADOWS"] = "MDWS",
        ["MOUNTAIN"] = "MTN", ["PARKWAY"] = "PKWY", ["PLACE"] = "PL", ["PLAZA"] = "PLZ", ["POINT"] = "PT", ["RIDGE"] = "RDG",
        ["ROAD"] = "RD", ["ROUTE"] = "RTE", ["SQUARE"] = "SQ", ["STATION"] = "STA", ["STREET"] = "ST", ["TERRACE"] = "TER",
        ["TRAIL"] = "TRL", ["TURNPIKE"] = "TPKE", ["VALLEY"] = "VLY", ["VIEW"] = "VW", ["VILLAGE"] = "VLG",
        ["NORTH"] = "N", ["SOUTH"] = "S", ["EAST"] = "E", ["WEST"] = "W", ["NORTHEAST"] = "NE", ["NORTHWEST"] = "NW",
        ["SOUTHEAST"] = "SE", ["SOUTHWEST"] = "SW",
        ["APARTMENT"] = "APT", ["BUILDING"] = "BLDG", ["DEPARTMENT"] = "DEPT", ["FLOOR"] = "FL", ["HANGAR"] = "HNGR", ["ROOM"] = "RM",
        ["SPACE"] = "SPC", ["SUITE"] = "STE", ["TRAILER"] = "TRLR", ["OFFICE"] = "OFC",
    };

    public static Efw2Address Of(string? street, string? city, string? state, string? zip, string? country)
    {
        var (location, delivery) = SplitStreet(street);
        if (Efw2Input.IsForeign(country))
        {
            return new Efw2Address(location, delivery, city ?? string.Empty, string.Empty, string.Empty, string.Empty,
                state ?? string.Empty, zip ?? string.Empty, Efw2Input.CountryCode(country) ?? string.Empty);
        }

        var (code, extension) = Efw2Fields.Zip(zip);
        return new Efw2Address(location, delivery, city ?? string.Empty, Efw2Input.StateCode(state) ?? state ?? string.Empty,
            code, extension, string.Empty, string.Empty, string.Empty);
    }

    /// <summary>Writes the address at the positions a record gives its location address, delivery address and foreign state, the other fields following each.</summary>
    public void WriteTo(Efw2Record record, int location, int delivery, int foreign)
    {
        record
            .Text(location, location + FieldLength - 1, Location)
            .Text(delivery, delivery + 21, Delivery)
            .Text(delivery + 22, delivery + 43, City)
            .Text(delivery + 44, delivery + 45, State)
            .Text(delivery + 46, delivery + 50, Zip)
            .Text(delivery + 51, delivery + 54, ZipExtension)
            .Text(foreign, foreign + 22, ForeignState)
            .Text(foreign + 23, foreign + 37, ForeignPostalCode)
            .Text(foreign + 38, foreign + 39, CountryCode);
    }

    /// <summary>The street as a location address and a delivery address: whole when it fits, and otherwise with its suite, apartment or attention line moved to the location address and long words shortened as USPS Publication 28 does.</summary>
    internal static (string Location, string Delivery) SplitStreet(string? street)
    {
        var whole = Efw2Fields.Clean(street);
        if (whole.Length <= FieldLength)
            return (string.Empty, whole);

        var parts = (street ?? string.Empty)
            .Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Efw2Fields.Clean)
            .Where(p => p.Length > 0)
            .ToList();

        string location;
        string delivery;
        if (parts.Count > 1)
        {
            var secondary = parts.Where(IsLocationLine).ToList();
            if (secondary.Count == 0)
            {
                var main = parts.FirstOrDefault(p => char.IsAsciiDigit(p[0]) || p.StartsWith("PO ", StringComparison.OrdinalIgnoreCase)) ?? parts[^1];
                secondary = parts.Where(p => !ReferenceEquals(p, main)).ToList();
            }

            location = string.Join(", ", secondary);
            delivery = string.Join(" ", parts.Except(secondary));
            if (delivery.Length == 0)
                (location, delivery) = (string.Empty, whole);
        }
        else
        {
            (location, delivery) = SplitAtUnit(whole);
        }

        return (Shorten(location), Shorten(delivery));
    }

    private static bool IsLocationLine(string part)
    {
        var words = part.Split(' ');
        return Attention.Contains(words[0]) || words[0].StartsWith('#')
               || (Units.Contains(words[0].TrimEnd('.')) && words.Length > 1)
               || (words.Length > 1 && IsOrdinal(words[0]) && words[1].TrimEnd('.') is var floor && (floor.Equals("FL", StringComparison.OrdinalIgnoreCase) || floor.Equals("FLOOR", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>A one-line street split before its unit, such as "Suite 4000" or "2nd Floor", keeping at least a number and a street name in the delivery address.</summary>
    private static (string Location, string Delivery) SplitAtUnit(string street)
    {
        var words = street.Split(' ');
        for (var i = 2; i < words.Length; i++)
        {
            var word = words[i].TrimEnd('.', ',');
            var at = -1;
            if (word.StartsWith('#'))
                at = i;
            else if (Units.Contains(word) && i + 1 < words.Length && (words[i + 1].Any(char.IsAsciiDigit) || words[i + 1].Length <= 2))
                at = i;
            else if ((word.Equals("FL", StringComparison.OrdinalIgnoreCase) || word.Equals("FLOOR", StringComparison.OrdinalIgnoreCase)) && i >= 3 && IsOrdinal(words[i - 1]))
                at = i - 1;

            if (at >= 2)
                return (string.Join(' ', words[at..]), string.Join(' ', words[..at]));
        }

        return (string.Empty, street);
    }

    private static bool IsOrdinal(string word) =>
        word.Length > 2 && word[..^2].All(char.IsAsciiDigit) && word[^2..].ToUpperInvariant() is "ST" or "ND" or "RD" or "TH";

    /// <summary>The line with its words shortened from the end, as USPS Publication 28 abbreviates them, until it fits.</summary>
    private static string Shorten(string line)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = words.Length - 1; i > 0 && string.Join(' ', words).Length > FieldLength; i--)
        {
            if (Abbreviations.TryGetValue(words[i].TrimEnd('.', ','), out var shorter))
                words[i] = shorter;
        }

        return string.Join(' ', words);
    }
}
