namespace ArgoBooks.Core.Services.Accountants;

/// <summary>An accountant's referral code: letters and digits, 4 to 20 long, such as shahco.</summary>
public static class AccountantCodes
{
    public const int MinLength = 4;
    public const int MaxLength = 20;

    /// <summary>The source the upgrade window opens from when Premium is needed to give an accountant the books.</summary>
    public const string UpgradeSource = "accountant-copy";

    /// <summary>The code as typed, without spaces and in capitals, the way the upgrade window shows it.</summary>
    public static string Normalize(string? code) =>
        new string((code ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();

    public static bool IsValid(string? code)
    {
        var normalized = Normalize(code);
        return normalized.Length is >= MinLength and <= MaxLength && normalized.All(char.IsAsciiLetterOrDigit);
    }

    /// <summary>The source the code travels to checkout as, which the website's affiliate checks credit to the accountant.</summary>
    public static string SourceFor(string code) => "acct-" + Normalize(code).ToLowerInvariant();
}
