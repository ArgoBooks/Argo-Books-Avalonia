using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Philippines;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>A data file BIR's desktop modules read, named as BIR asks, with its comma-separated lines.</summary>
public sealed record BirDatFile(string Name, IReadOnlyList<string> Lines)
{
    /// <summary>The lines, each ended with a carriage return and line feed as BIR's own modules write them.</summary>
    public string Text => string.Concat(Lines.Select(l => l + "\r\n"));

    /// <summary>The file's bytes in the Latin-1 code page, which keeps Ñ as the one letter BIR allows beyond plain A to Z.</summary>
    public byte[] Bytes => Encoding.Latin1.GetBytes(Text);
}

/// <summary>What a data file can't be made without, such as a supplier's TIN, said so the owner knows what to fill in.</summary>
public sealed record BirDatProblem(string Kind, string Name);

/// <summary>How BIR's RELIEF and alphalist modules write a company's TIN, names, amounts and dates.</summary>
public static class BirDat
{
    /// <summary>The company's 9-digit TIN, or empty when it has none yet.</summary>
    public static string CompanyTin(CompanyData data) => NineDigits(data.Settings.Company.Philippines?.Tin);

    /// <summary>The 3-character RDO code, such as 050.</summary>
    public static string Rdo(CompanyData data) =>
        (data.Settings.Company.Philippines?.Rdo ?? string.Empty).Trim() is var rdo && rdo.Length is > 0 and < 3 && rdo.All(char.IsAsciiDigit) ? rdo.PadLeft(3, '0') : rdo.ToUpperInvariant();

    /// <summary>The company's problems for any BIR data file: a TIN and an RDO code.</summary>
    public static IEnumerable<BirDatProblem> CompanyProblems(CompanyData data)
    {
        if (CompanyTin(data).Length == 0)
            yield return new BirDatProblem("company-tin", data.Settings.Company.Name);
        if (Rdo(data).Length != 3)
            yield return new BirDatProblem("company-rdo", data.Settings.Company.Name);
    }

    public static string NineDigits(string? tin)
    {
        string digits = new((tin ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        return digits.Length >= 9 ? digits[..9] : string.Empty;
    }

    /// <summary>The 4-digit branch code the alphalist uses, from a branch code of any length: 00000 becomes 0000.</summary>
    public static string Branch4(string? branch)
    {
        string digits = new((branch ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        return digits.PadLeft(4, '0')[^4..];
    }

    /// <summary>
    /// A name or address as the modules accept it: upper case, accents taken off every letter but Ñ, "&amp;" written as AND,
    /// and the characters they refuse (" $ ' , \ | ` ~) left out, cut to the field's length.
    /// </summary>
    public static string Clean(string? text, int length)
    {
        var plain = new StringBuilder();
        foreach (char c in (text ?? string.Empty).Replace("&", " AND ", StringComparison.Ordinal).Normalize(NormalizationForm.FormD))
        {
            if (c is '\u0303' && plain.Length > 0 && plain[^1] is 'N' or 'n')
                plain[^1] = plain[^1] == 'N' ? 'Ñ' : 'ñ';
            else if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || char.IsControl(c) || "\"$',\\|`~".Contains(c))
                continue;
            else
                plain.Append(c is >= ' ' and <= '~' or 'ñ' or 'Ñ' ? c : ' ');
        }

        string clean = string.Join(" ", plain.ToString().ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length > length ? clean[..length].TrimEnd() : clean;
    }

    /// <summary>A text field in double quotes, or nothing at all when it is empty.</summary>
    public static string Quoted(string text) => text.Length == 0 ? string.Empty : $"\"{text}\"";

    /// <summary>An amount with two decimals and no thousands separator: 8928.57.</summary>
    public static string Amount(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>The person's last, first and middle names split from one name, the last word taken as the last name.</summary>
    public static (string Last, string First, string Middle) SplitName(string name)
    {
        string[] words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length switch
        {
            0 => (string.Empty, string.Empty, string.Empty),
            1 => (words[0], string.Empty, string.Empty),
            _ => (words[^1], string.Join(" ", words[..^1]), string.Empty),
        };
    }

    public static CompanyPhilippines Ph(CompanyData data) => data.Settings.Company.Philippines ?? new CompanyPhilippines();
}
