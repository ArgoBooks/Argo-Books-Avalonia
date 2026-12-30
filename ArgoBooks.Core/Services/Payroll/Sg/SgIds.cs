using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Payroll.Sg;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Checks the shape of Singapore identity numbers, UENs, CPF Submission Numbers and postal codes, and masks an ID for display.</summary>
public static partial class SgIds
{
    private static readonly int[] Weights = [2, 7, 6, 5, 4, 3, 2];

    private const string NricLetters = "JZIHGFEDCBA";

    private const string FinLetters = "XWUTRQPNMLK";

    [GeneratedRegex(@"^[STFGM][0-9]{7}[A-Z]$")]
    private static partial Regex NricOrFinPattern();

    [GeneratedRegex(@"^[0-9]{12}$")]
    private static partial Regex MalaysianIcPattern();

    [GeneratedRegex(@"^[A-Z0-9]{8,9}[A-Z]$")]
    private static partial Regex UenPattern();

    [GeneratedRegex(@"^[A-Z0-9]{8,9}[A-Z][A-Z]{3}[0-9]{2}$")]
    private static partial Regex CsnPattern();

    [GeneratedRegex(@"^[0-9]{6}$")]
    private static partial Regex PostalCodePattern();

    [GeneratedRegex(@"^[ST][0-9]{7}[A-Z]$")]
    private static partial Regex CpfAccountPattern();

    /// <summary>The value trimmed and in capitals, as the checks read it and the files carry it.</summary>
    public static string Normalize(string? value) => (value ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>The ID's type from its first letter, whether it has the right shape, and whether its check letter matches (null for an M FIN, which has no published check).</summary>
    public static SgIdCheck Check(string? id)
    {
        string value = Normalize(id);
        if (value.Length == 0) return new SgIdCheck(null, false, null);
        if (MalaysianIcPattern().IsMatch(value)) return new SgIdCheck(SgIdType.MalaysianIc, true, null);

        char prefix = value[0];
        SgIdType? type = prefix switch
        {
            'S' or 'T' => SgIdType.Nric,
            'F' or 'G' or 'M' => SgIdType.Fin,
            _ => null
        };
        if (type is null) return new SgIdCheck(null, false, null);
        if (!NricOrFinPattern().IsMatch(value)) return new SgIdCheck(type, false, null);
        if (prefix == 'M') return new SgIdCheck(type, true, null);

        return new SgIdCheck(type, true, ExpectedLetter(value) == value[8]);
    }

    /// <summary>NRIC or FIN when the number is one of those, read from its first letter; otherwise the type saved with the employee.</summary>
    public static SgIdType TypeOf(SgEmployee sg) =>
        Check(sg.IdNumber) is { Shape: true, Type: SgIdType type and (SgIdType.Nric or SgIdType.Fin) } ? type : sg.IdType;

    private static char ExpectedLetter(string value)
    {
        int sum = 0;
        for (int i = 0; i < Weights.Length; i++)
        {
            sum += (value[i + 1] - '0') * Weights[i];
        }

        // NRICs and FINs issued from 2000 (T and G) carry an offset of 4.
        char prefix = value[0];
        if (prefix is 'T' or 'G') sum += 4;

        string letters = prefix is 'S' or 'T' ? NricLetters : FinLetters;
        return letters[sum % 11];
    }

    public static bool IsUen(string? uen) => UenPattern().IsMatch(Normalize(uen));

    public static bool IsCsn(string? csn) => CsnPattern().IsMatch(Normalize(csn));

    public static bool IsPostalCode(string? code)
    {
        string value = Normalize(code);
        return PostalCodePattern().IsMatch(value) && value != "000000" && value != "999999";
    }

    /// <summary>The first character and the last four shown, the rest as stars, as PDPC's NRIC guidance expects.</summary>
    public static string Mask(string id)
    {
        string value = Normalize(id);
        if (value.Length <= 4) return new string('*', value.Length);

        int hidden = value.Length - 4;
        return hidden >= 5
            ? value[0] + new string('*', hidden - 1) + value[^4..]
            : new string('*', hidden) + value[^4..];
    }

    /// <summary>Only an S or T NRIC has a CPF account, so only these go in the CPF submission's detail records.</summary>
    public static bool HasCpfAccount(string? id) => CpfAccountPattern().IsMatch(Normalize(id));
}
