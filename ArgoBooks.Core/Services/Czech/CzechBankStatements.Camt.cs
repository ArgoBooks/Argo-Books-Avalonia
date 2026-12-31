using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ArgoBooks.Core.Models.BankMatching;

namespace ArgoBooks.Core.Services.Czech;

public static partial class CzechBankStatements
{
    /// <summary>A camt.053 statement, in the ČBA's 001.08 standard or the older 001.02 that Komerční banka, ČSOB and Air Bank still write, or null when the text is not one.</summary>
    internal static CzechStatement? ReadCamt(string text)
    {
        if (!text.Contains("BkToCstmrStmt", StringComparison.Ordinal)) return null;

        // ČSOB's merged download puts several XML documents one after another in a single file, so they are read as one.
        var body = XmlDeclaration().Replace(text.Replace("\uFEFF", ""), "");
        XElement root;
        try
        {
            root = XElement.Parse("<Statements>" + body + "</Statements>", LoadOptions.None);
        }
        catch (XmlException)
        {
            return null;
        }

        string? bankCode = null, account = null;
        var lines = new List<BankStatementLine>();
        foreach (var document in Children(root, "Document"))
        {
            var older = !document.Name.NamespaceName.Contains("camt.053.001.08", StringComparison.Ordinal);
            foreach (var statement in Descendants(document, "Stmt"))
            {
                var (stmtBank, stmtAccount) = StatementAccount(Child(statement, "Acct"));
                bankCode ??= stmtBank;
                account ??= stmtAccount;
                foreach (var entry in Children(statement, "Ntry"))
                {
                    if (CamtLine(entry, older, lines.Count) is { } line)
                        lines.Add(line);
                }
            }
        }

        return account == null && lines.Count == 0 ? null : new CzechStatement(CzechStatementFormat.Camt053, bankCode, account, lines);
    }

    /// <summary>The statement account's bank and its number as Czech banks write it.</summary>
    private static (string? Bank, string? Account) StatementAccount(XElement? acct)
    {
        var iban = Value(acct, "Id", "IBAN");
        var bank = iban is { Length: 24 } && iban.StartsWith("CZ", StringComparison.OrdinalIgnoreCase)
            ? iban[4..8]
            : AgentBankCode(Child(acct, "Svcr"));
        if (iban != null)
            return (bank, IbanText(iban));
        return (bank, DomesticAccount(Value(acct, "Id", "Othr", "Id"), bank));
    }

    private static BankStatementLine? CamtLine(XElement entry, bool older, int index)
    {
        // Only booked entries move the balance; KB also sends INFO entries and others send PDNG ones that are still pending.
        var status = Value(entry, "Sts", "Cd") ?? Child(entry, "Sts")?.Value.Trim();
        if (!string.IsNullOrEmpty(status) && !status.Equals("BOOK", StringComparison.OrdinalIgnoreCase)) return null;

        if (!decimal.TryParse(Value(entry, "Amt"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)) return null;
        var debit = string.Equals(Value(entry, "CdtDbtInd"), "DBIT", StringComparison.OrdinalIgnoreCase);
        if (debit) amount = -amount;

        var date = CamtDate(Child(entry, "BookgDt")) ?? CamtDate(Child(entry, "ValDt"));
        if (date == null) return null;

        var details = Child(Child(entry, "NtryDtls"), "TxDtls");
        var parties = Child(details, "RltdPties");
        // The other party is the payer of money in and the payee of money out.
        var side = debit ? "Cdtr" : "Dbtr";
        var party = Child(parties, side);
        var partyAccount = Child(parties, side + "Acct");
        var name = Text(Value(party, "Pty", "Nm") ?? Value(party, "Nm") ?? Value(partyAccount, "Nm"));

        var agentBank = AgentBankCode(Child(Child(details, "RltdAgts"), side + "Agt"));
        var iban = Value(partyAccount, "Id", "IBAN");
        var counterAccount = iban != null ? IbanText(iban) : DomesticAccount(Value(partyAccount, "Id", "Othr", "Id"), agentBank);

        var remittance = Child(details, "RmtInf");
        var message = Join([
            .. Children(remittance, "Ustrd").Select(e => e.Value),
            Value(details, "AddtlTxInf"),
            Value(entry, "AddtlNtryInf")
        ]);

        var (vs, ks, ss) = CamtSymbols(details, remittance, older);
        var line = NewLine(date.Value, amount, Join(name, message), index);
        line.CounterpartyName = name;
        line.CounterpartyAccount = counterAccount;
        line.VariableSymbol = vs;
        line.ConstantSymbol = ks;
        line.SpecificSymbol = ss;
        line.RawReference = Value(entry, "AcctSvcrRef") ?? Value(details, "Refs", "AcctSvcrRef") ?? Value(entry, "NtryRef") ?? "";
        return line;
    }

    /// <summary>The symbols a payment carries, where the ČBA standard puts them and where the older statements did.</summary>
    private static (string? Vs, string? Ks, string? Ss) CamtSymbols(XElement? details, XElement? remittance, bool older)
    {
        string? vs = null, ks = null, ss = null;

        // The ČBA standard writes each symbol as its own structured reference, VS:, SS: or KS: followed by its digits.
        var references = Descendants(remittance, "Strd")
            .SelectMany(s => Descendants(s, "Ref").Concat(Descendants(s, "AddtlRmtInf")))
            .Select(e => e.Value);
        foreach (var reference in references)
        {
            var match = PrefixedSymbol().Match(reference);
            if (!match.Success) continue;
            var digits = match.Groups["digits"].Value;
            switch (match.Groups["kind"].Value.ToUpperInvariant())
            {
                case "VS": vs ??= Symbol(digits); break;
                case "SS": ss ??= Symbol(digits); break;
                case "KS": ks ??= ConstantSymbol(digits); break;
            }
        }

        // A SEPA payment within Czechia carries them in its end-to-end reference as /VS.../SS.../KS..., which Air Bank also writes for domestic ones.
        var endToEnd = Value(details, "Refs", "EndToEndId");
        if (endToEnd != null && endToEnd.StartsWith('/'))
        {
            vs ??= Symbol(SlashSymbol(endToEnd, "VS"));
            ss ??= Symbol(SlashSymbol(endToEnd, "SS"));
            ks ??= ConstantSymbol(SlashSymbol(endToEnd, "KS"));
        }
        else if (older)
        {
            // In the 001.02 statements the end-to-end reference holds the VS, the instruction id the KS and the payment information id the SS, when the payer gave no reference of their own.
            vs ??= Symbol(BareSymbol(endToEnd, "VS"));
            ks ??= ConstantSymbol(BareSymbol(Value(details, "Refs", "InstrId"), "KS"));
            ss ??= Symbol(BareSymbol(Value(details, "Refs", "PmtInfId"), "SS"));
        }

        return (vs, ks, ss);
    }

    private static string? SlashSymbol(string reference, string kind)
    {
        // Air Bank documents the form as /VS[N10]/ SS[N10]/KS[N4], with a space after one of the slashes.
        var match = Regex.Match(reference, @"/\s*" + kind + @"\s*(\d{1,10})", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>A reference that is only a symbol's digits, maybe with its two letters in front, such as VS2027039.</summary>
    private static string? BareSymbol(string? reference, string kind)
    {
        var match = Regex.Match(reference?.Trim() ?? "", "^(?:" + kind + @")?\s*(\d{1,10})$", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>A domestic account written as digits, with the prefix either before a dash or as the digits beyond the last ten.</summary>
    private static string? DomesticAccount(string? id, string? bankCode)
    {
        var value = (id ?? "").Trim();
        if (value.Length == 0) return null;
        var match = DomesticAccountPattern().Match(value);
        if (!match.Success) return value;
        if (match.Groups["prefix"].Success)
            return AccountText(match.Groups["prefix"].Value, match.Groups["number"].Value, bankCode);
        var digits = match.Groups["number"].Value;
        return digits.Length > 10
            ? AccountText(digits[..^10], digits[^10..], bankCode)
            : AccountText("", digits, bankCode);
    }

    /// <summary>The bank code of a bank in a camt agent element, from the code itself or from its BIC.</summary>
    private static string? AgentBankCode(XElement? agent)
    {
        var institution = Child(agent, "FinInstnId");
        var code = Value(institution, "Othr", "Id") ?? Value(institution, "ClrSysMmbId", "MmbId");
        if (code is { Length: 4 } && code.All(char.IsAsciiDigit)) return code;
        return BankCodeOfBic(Value(institution, "BICFI") ?? Value(institution, "BIC"));
    }

    private static DateTime? CamtDate(XElement? element)
    {
        var text = Value(element, "Dt") ?? Value(element, "DtTm");
        return text is { Length: >= 10 } && DateTime.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    private static XElement? Child(XElement? parent, string name) =>
        parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static IEnumerable<XElement> Children(XElement? parent, string name) =>
        parent?.Elements().Where(e => e.Name.LocalName == name) ?? [];

    private static IEnumerable<XElement> Descendants(XElement? parent, string name) =>
        parent?.Descendants().Where(e => e.Name.LocalName == name) ?? [];

    /// <summary>The trimmed text at the end of a path of child elements, or null when the path or its text is missing.</summary>
    private static string? Value(XElement? parent, params string[] path)
    {
        var element = parent;
        foreach (var name in path)
            element = Child(element, name);
        var value = element?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    [GeneratedRegex(@"<\?xml[^>]*\?>")]
    private static partial Regex XmlDeclaration();

    [GeneratedRegex(@"^\s*(?<kind>VS|SS|KS)\s*:?\s*(?<digits>\d{1,10})\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PrefixedSymbol();

    [GeneratedRegex(@"^(?:(?<prefix>\d{1,6})-)?(?<number>\d{2,16})$")]
    private static partial Regex DomesticAccountPattern();
}
