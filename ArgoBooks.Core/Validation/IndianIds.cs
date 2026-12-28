using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Validation;

/// <summary>What is wrong with a GSTIN, if anything, in the order the checks run.</summary>
public enum GstinIssue
{
    None,
    Missing,
    WrongLength,
    BadStateCode,
    BadPan,
    BadPattern,
    NotYourPan,
    BadCheckCharacter
}

/// <summary>The outcome of checking a GSTIN.</summary>
/// <param name="Issue">The first problem found, or <see cref="GstinIssue.None"/>.</param>
/// <param name="State">The state or territory it is registered in, or null when it has none or the code is wrong.</param>
/// <param name="Pan">The PAN inside it, or null when it is built on something else, such as a TAN or a foreign registration.</param>
public sealed record GstinResult(GstinIssue Issue, GstState? State, string? Pan)
{
    public bool IsValid => Issue == GstinIssue.None;
}

/// <summary>Checks the Indian tax, bank and payroll numbers a company, customer, supplier or employee carries.</summary>
public static partial class IndianIds
{
    public const string GstinLengthMessage = "A GSTIN has 15 characters.";
    public const string GstinStateCodeMessage = "The first two digits should be a state code, like 27 for Maharashtra.";
    public const string GstinPanMessage = "Characters 3 to 12 should be a PAN, like AKXPD4821M.";
    public const string GstinPatternMessage = "This doesn't follow the GSTIN pattern. Check for a typing mistake.";
    public const string GstinYourPanMessage = "Characters 3 to 12 should be your PAN, {0}.";
    public const string GstinCheckCharacterMessage = "The last character doesn't match the rest. Check for a typing mistake.";
    public const string PanMessage = "A PAN is 5 letters, 4 digits and a letter, like AKXPD4821M.";
    public const string TanMessage = "A TAN is 4 letters, 5 digits and a letter, like PNED12345F.";
    public const string IfscMessage = "An IFSC is 4 letters, a zero and 6 letters or digits, like HDFC0000123.";
    public const string UpiIdMessage = "A UPI ID looks like name@bank.";
    public const string UanMessage = "A UAN is 12 digits, like 101876543210.";
    public const string EsiNumberMessage = "An ESI IP number is 10 digits, like 3415678901.";

    private const string Base36 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    [GeneratedRegex(@"^[A-Z]{5}[0-9]{4}[A-Z]$")]
    private static partial Regex PanPattern();

    [GeneratedRegex(@"^[A-Z]{4}[0-9]{5}[A-Z]$")]
    private static partial Regex TanPattern();

    // UN bodies, embassies, non-resident taxable persons and overseas online services get a year, a country code and a serial number in place of a PAN.
    [GeneratedRegex(@"^[0-9]{2}[A-Z]{3}[0-9]{5}$")]
    private static partial Regex ForeignRegistrationPattern();

    [GeneratedRegex(@"^[A-Z]{4}0[A-Z0-9]{6}$")]
    private static partial Regex IfscPattern();

    [GeneratedRegex(@"^[A-Za-z0-9._-]+@[A-Za-z][A-Za-z0-9]{1,63}$")]
    private static partial Regex UpiIdPattern();

    [GeneratedRegex(@"^[0-9]{12}$")]
    private static partial Regex UanPattern();

    [GeneratedRegex(@"^[0-9]{10}$")]
    private static partial Regex EsiNumberPattern();

    /// <summary>Removes every space and upper-cases the rest, the form these numbers are stored and compared in.</summary>
    public static string Clean(string? value) =>
        value == null ? "" : new string(value.Where(c => !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant).ToArray());

    #region GSTIN

    /// <summary>Checks a GSTIN's length, state code, layout and check character, and against the company's own PAN when one is given.</summary>
    public static GstinResult CheckGstin(string? gstin, string? ownPan = null)
    {
        var number = Clean(gstin);
        if (number.Length == 0) return new(GstinIssue.Missing, null, null);
        if (number.Length != 15) return new(GstinIssue.WrongLength, null, null);

        var idPart = number[2..12];
        var panBased = PanPattern().IsMatch(idPart);
        var tanBased = TanPattern().IsMatch(idPart);
        var foreignBased = ForeignRegistrationPattern().IsMatch(idPart);

        var code = number[..2];
        var state = GstStates.ForGstin(code);
        if (state == null && !(code == GstStates.CentreJurisdictionCode && foreignBased))
            return new(GstinIssue.BadStateCode, null, null);

        if (!panBased && !tanBased && !foreignBased)
            return new(GstinIssue.BadPan, state, null);
        var tailFits = foreignBased
            ? IsAsciiLetter(number[12]) && IsAsciiLetter(number[13])
            : IsEntityNumber(number[12]) && IsAsciiLetter(number[13]);
        if (!tailFits)
            return new(GstinIssue.BadPattern, state, null);

        var pan = panBased ? idPart : null;
        var expectedPan = Clean(ownPan);
        if (expectedPan.Length > 0 && pan != expectedPan)
            return new(GstinIssue.NotYourPan, state, pan);

        return GstinCheckCharacter(number[..14]) == number[14]
            ? new(GstinIssue.None, state, pan)
            : new(GstinIssue.BadCheckCharacter, state, pan);
    }

    /// <summary>The character GSTN computes from the first 14: doubling every second value, adding each product's two base-36 digits, and taking what brings the total to a multiple of 36.</summary>
    public static char GstinCheckCharacter(string first14)
    {
        if (first14.Length < 14 || first14.Take(14).Any(c => !Base36.Contains(c)))
            throw new ArgumentException("Needs 14 digits or capital letters.", nameof(first14));

        var sum = 0;
        for (var i = 0; i < 14; i++)
        {
            var product = Base36.IndexOf(first14[i]) * (i % 2 == 0 ? 1 : 2);
            sum += product / 36 + product % 36;
        }
        return Base36[(36 - sum % 36) % 36];
    }

    /// <summary>The English message for a GSTIN problem, for the screen to translate, or null when there is none to show. <see cref="GstinIssue.NotYourPan"/> has a place for the PAN.</summary>
    public static string? MessageFor(GstinIssue issue) => issue switch
    {
        GstinIssue.WrongLength => GstinLengthMessage,
        GstinIssue.BadStateCode => GstinStateCodeMessage,
        GstinIssue.BadPan => GstinPanMessage,
        GstinIssue.BadPattern => GstinPatternMessage,
        GstinIssue.NotYourPan => GstinYourPanMessage,
        GstinIssue.BadCheckCharacter => GstinCheckCharacterMessage,
        _ => null
    };

    private static bool IsEntityNumber(char c) => c is >= '1' and <= '9' or >= 'A' and <= 'Z';

    private static bool IsAsciiLetter(char c) => c is >= 'A' and <= 'Z';

    #endregion

    #region PAN and TAN

    /// <summary>Whether this is 5 letters, 4 digits and a letter. The last letter is a check character, but the Income Tax Department doesn't publish how it is worked out.</summary>
    public static bool IsPan(string? pan) => PanPattern().IsMatch(Clean(pan));

    /// <summary>Who a PAN belongs to, from its fourth character, in English for the screen to translate, or null when it isn't a PAN or the letter isn't one the Income Tax Department lists.</summary>
    public static string? PanHolder(string? pan)
    {
        var number = Clean(pan);
        if (!PanPattern().IsMatch(number)) return null;
        return number[3] switch
        {
            'P' => "Individual",
            'C' => "Company",
            'F' => "Firm or LLP",
            'H' => "HUF",
            'A' => "Association of persons",
            'T' => "Trust",
            'B' => "Body of individuals",
            'L' => "Local authority",
            'J' => "Artificial juridical person",
            'G' => "Government",
            _ => null
        };
    }

    /// <summary>Whether this is 4 letters, 5 digits and a letter.</summary>
    public static bool IsTan(string? tan) => TanPattern().IsMatch(Clean(tan));

    #endregion

    #region Bank, UPI and payroll numbers

    /// <summary>Whether this is a bank branch code: 4 letters for the bank, a zero, then 6 letters or digits for the branch.</summary>
    public static bool IsIfsc(string? ifsc) => IfscPattern().IsMatch(Clean(ifsc));

    /// <summary>Whether this looks like a UPI ID: a name of letters, digits, dots, hyphens or underscores, then @ and the payment app's handle.</summary>
    public static bool IsUpiId(string? upiId) => UpiIdPattern().IsMatch(upiId?.Trim() ?? "");

    /// <summary>Whether this is a 12-digit Universal Account Number from EPFO.</summary>
    public static bool IsUan(string? uan) => UanPattern().IsMatch(Clean(uan));

    /// <summary>Whether this is a 10-digit ESI insurance number.</summary>
    public static bool IsEsiNumber(string? number) => EsiNumberPattern().IsMatch(Clean(number));

    #endregion
}
