using System.Numerics;
using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>A Czech account number split into its parts: the prefix and the number at full length, and the four-digit bank code.</summary>
public sealed record CzechBankAccount(string Prefix, string Number, string BankCode)
{
    /// <summary>The account as Czech banks write it, such as 19-2000145399/0800.</summary>
    public override string ToString() => (Prefix.TrimStart('0') is { Length: > 0 } prefix ? prefix + "-" : "") + Number.TrimStart('0') + "/" + BankCode;
}

/// <summary>Reads Czech account numbers, checks them and turns them into IBANs, under ČNB decree 169/2011 Sb.</summary>
public static partial class CzechBankAccounts
{
    public const string AccountMessage = "Write the account as number/bank code, such as 2001234588/2010.";

    // The decree's annex weighs the digits from the left with these, and a valid prefix or number adds up to a multiple of 11.
    private static readonly int[] Weights = [6, 3, 7, 9, 10, 5, 8, 4, 2, 1];

    /// <summary>The banks whose statements Argo Books recognises, by their ČNB bank code.</summary>
    public static readonly IReadOnlyDictionary<string, string> Banks = new Dictionary<string, string>
    {
        ["0100"] = "Komerční banka",
        ["0300"] = "ČSOB",
        ["0800"] = "Česká spořitelna",
        ["2010"] = "Fio banka",
        ["3030"] = "Air Bank"
    };

    /// <summary>The account in a typed text, or null when it is not a Czech account number whose check digits add up.</summary>
    public static CzechBankAccount? Parse(string? text)
    {
        var match = AccountPattern().Match((text ?? "").Replace(" ", ""));
        if (!match.Success)
            return null;
        var prefix = match.Groups["prefix"].Value.PadLeft(6, '0');
        var number = match.Groups["number"].Value.PadLeft(10, '0');
        return Checks(prefix) && Checks(number) ? new CzechBankAccount(prefix, number, match.Groups["bank"].Value) : null;
    }

    /// <summary>The account's IBAN: CZ, two check digits, the bank code, then the prefix and the number at full length (decree § 4).</summary>
    public static string Iban(CzechBankAccount account)
    {
        var bban = account.BankCode + account.Prefix + account.Number;
        // C is 12 and Z is 35 when the country code becomes digits under ISO 13616.
        var check = 98 - (int)(BigInteger.Parse(bban + "123500") % 97);
        return $"CZ{check:00}{bban}";
    }

    /// <summary>An IBAN in groups of four, as it is printed for people to read.</summary>
    public static string Grouped(string iban) => string.Join(' ', iban.Chunk(4).Select(c => new string(c)));

    public static string? BankName(string? bankCode) => bankCode != null && Banks.TryGetValue(bankCode, out var name) ? name : null;

    private static bool Checks(string digits) =>
        digits.PadLeft(10, '0').Select((c, i) => (c - '0') * Weights[i]).Sum() % 11 == 0;

    [GeneratedRegex(@"^(?:(?<prefix>\d{1,6})-)?(?<number>\d{2,10})/(?<bank>\d{4})$")]
    private static partial Regex AccountPattern();
}
