using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>The layouts Czech banks write their statement downloads in.</summary>
public enum CzechStatementFormat
{
    Camt053,
    Gpc,
    FioCsv,
    KbCsv
}

/// <summary>A statement read from a Czech bank's download, with the bank and account it is for.</summary>
/// <param name="BankCode">The ČNB code of the bank that wrote it, or null when the layout does not tell.</param>
/// <param name="Account">The statement's account as Czech banks write it, or null when the file does not hold it.</param>
public sealed record CzechStatement(CzechStatementFormat Format, string? BankCode, string? Account, List<BankStatementLine> Lines)
{
    public string? BankName => CzechBankAccounts.BankName(BankCode);

    /// <summary>The format's name as the bank's own help pages give it: Česká spořitelna and Air Bank call the 074/075 records ABO, the others GPC.</summary>
    public string FormatName => Format switch
    {
        CzechStatementFormat.Camt053 => "camt.053 XML",
        CzechStatementFormat.Gpc => BankCode is "0800" or "3030" ? "ABO" : "GPC",
        _ => "CSV"
    };
}

/// <summary>Reads the statement downloads of Czech banks: camt.053 XML under the ČBA standard, the GPC/ABO fixed records, and the CSV exports of Fio banka and Komerční banka. The layouts are in docs/sources/czech/banks.</summary>
public static partial class CzechBankStatements
{
    /// <summary>The extensions only the Czech layouts use, which the CSV and Excel readers never see.</summary>
    public static readonly string[] Extensions = [".xml", ".gpc", ".abo"];

    public static bool IsStatementFile(string? path) =>
        Extensions.Contains(Path.GetExtension(path ?? "").ToLowerInvariant());

    private static readonly Encoding Windows1250 = CodePagesEncodingProvider.Instance.GetEncoding(1250)!;

    // The ČNB register of payment system codes gives these BICs to the banks whose statements are recognised.
    private static readonly Dictionary<string, string> BankCodesByBic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KOMBCZPP"] = "0100",
        ["CEKOCZPP"] = "0300",
        ["GIBACZPX"] = "0800",
        ["FIOBCZPP"] = "2010",
        ["AIRACZPP"] = "3030"
    };

    /// <summary>A statement file in any of the Czech layouts, or null when it is none of them.</summary>
    /// <param name="ownAccount">The company's own account, such as 19-2000145399/0800, which names the bank when a GPC file does not.</param>
    public static CzechStatement? Read(string path, string? ownAccount = null)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return Read(buffer.ToArray(), ownAccount);
        }
        catch (IOException ex) { throw new UnreadableStatementFileException(Path.GetFileName(path), ex); }
        catch (UnauthorizedAccessException ex) { throw new UnreadableStatementFileException(Path.GetFileName(path), ex); }
    }

    /// <summary>The file's bytes read as camt.053, GPC, Fio CSV or KB CSV, or null when they are none of them.</summary>
    public static CzechStatement? Read(byte[] content, string? ownAccount = null)
    {
        var text = Decode(content);
        return ReadCamt(text) ?? ReadGpc(text, ownAccount) ?? ReadFioCsv(text) ?? ReadKbCsv(text);
    }

    /// <summary>A text download read as a Fio or KB CSV, or GPC records saved with a .txt or .csv name, or null when it is none of them.</summary>
    public static CzechStatement? ReadText(byte[] content, string? ownAccount = null)
    {
        var text = Decode(content);
        return ReadFioCsv(text) ?? ReadKbCsv(text) ?? ReadGpc(text, ownAccount);
    }

    /// <summary>UTF-8 when the bytes are valid UTF-8, as Fio and ČSOB write, and otherwise Windows-1250, which Komerční banka and Česká spořitelna require for Czech letters.</summary>
    internal static string Decode(byte[] content)
    {
        try
        {
            var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content);
            return text.TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return Windows1250.GetString(content);
        }
    }

    private static BankStatementLine NewLine(DateTime date, decimal amount, string description, int index) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Date = date,
        Amount = amount,
        Description = description,
        MatchStatus = BankLineMatchStatus.Unmatched,
        SourceRowIndex = index
    };

    /// <summary>A variable or specific symbol without the zeros in front, which carry no meaning, or null when it is empty or only zeros.</summary>
    internal static string? Symbol(string? value)
    {
        var digits = Digits(value).TrimStart('0');
        return digits.Length == 0 ? null : digits;
    }

    /// <summary>A constant symbol at its usual four digits, or null when it is empty or only zeros.</summary>
    internal static string? ConstantSymbol(string? value)
    {
        var digits = Digits(value);
        if (digits.TrimStart('0').Length == 0) return null;
        return digits.Length > 4 && digits.TrimStart('0').Length <= 4 ? digits[^4..] : digits.PadLeft(4, '0');
    }

    private static string Digits(string? value) => new((value ?? "").Where(char.IsAsciiDigit).ToArray());

    private static string? Text(string? value)
    {
        var text = WhiteSpace().Replace(value ?? "", " ").Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>The parts that say something, each once, joined with a space.</summary>
    private static string Join(params string?[] parts)
    {
        var result = "";
        foreach (var part in parts.Select(Text).OfType<string>())
            result = OfxStatementReader.Description(result, part);
        return result;
    }

    /// <summary>A Czech account as banks write it, from its prefix, number and bank code, or the number alone when the bank is not known.</summary>
    internal static string? AccountText(string? prefix, string? number, string? bankCode)
    {
        var p = Digits(prefix).TrimStart('0');
        var n = Digits(number).TrimStart('0');
        if (n.Length == 0) return null;
        var account = (p.Length > 0 ? p + "-" : "") + n;
        return bankCode is { Length: 4 } && bankCode != "0000" ? account + "/" + bankCode : account;
    }

    /// <summary>A Czech IBAN as the account it stands for, such as 19-2000145399/0800, and any other IBAN as it is.</summary>
    internal static string IbanText(string iban)
    {
        var compact = iban.Replace(" ", "").ToUpperInvariant();
        return CzechIban().IsMatch(compact)
            ? AccountText(compact[8..14], compact[14..24], compact[4..8])!
            : compact;
    }

    /// <summary>The bank code a BIC stands for, among the banks whose statements are recognised.</summary>
    internal static string? BankCodeOfBic(string? bic)
    {
        var compact = (bic ?? "").Trim();
        return compact.Length >= 8 && BankCodesByBic.TryGetValue(compact[..8], out var code) ? code : null;
    }

    /// <summary>A Czech amount, written with a decimal comma or point and maybe spaces between the thousands.</summary>
    internal static decimal? ParseAmount(string? value)
    {
        var compact = (value ?? "").Replace(" ", "").Replace("\u00A0", "").Replace(',', '.');
        return decimal.TryParse(compact, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            ? amount
            : null;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

    [GeneratedRegex(@"^CZ\d{22}$")]
    private static partial Regex CzechIban();
}
