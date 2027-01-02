using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static ArgoBooks.Core.Services.CamtXml;

namespace ArgoBooks.Core.Services.Integrations;

public static partial class WiseStatementReader
{
    /// <summary>The ISO 20022 bank transaction codes for charges, commission and fees.</summary>
    private static readonly HashSet<string> FeeSubFamilies = ["CHRG", "COMM", "FEES"];

    /// <summary>Each statement in a Wise CAMT.053 file, or null when the text is no camt.053 statement or was not written by Wise.</summary>
    private static List<WiseStatement>? ReadCamt(string text)
    {
        if (ParseStatements(text) is not { } root || !WroteByWise(root))
            return null;

        var statements = new List<WiseStatement>();
        foreach (var statement in Descendants(root, "Stmt"))
        {
            if (CamtStatement(statement) is { } read)
                statements.Add(read);
        }
        return statements;
    }

    /// <summary>Whether the statements' own account is at Wise, by Wise's identifier code, name or IBAN, or the entries carry Wise's transaction ids.</summary>
    private static bool WroteByWise(XElement root)
    {
        foreach (var statement in Descendants(root, "Stmt"))
        {
            var account = Child(statement, "Acct");
            var servicer = Child(account, "Svcr");
            if (Descendants(servicer, "BICFI").Concat(Descendants(servicer, "BIC")).Any(e => e.Value.Trim().StartsWith("TRWI", StringComparison.OrdinalIgnoreCase))
                || Descendants(servicer, "Nm").Any(e => WiseName().IsMatch(e.Value))
                || (Value(account, "Id", "IBAN") is { } iban && WiseIban().IsMatch(iban.Replace(" ", ""))))
                return true;
            if (Children(statement, "Ntry").Any(e => (Value(e, "AcctSvcrRef") ?? Value(e, "NtryRef")) is { } id && WiseTransactionId().IsMatch(id)))
                return true;
        }
        return false;
    }

    private static WiseStatement? CamtStatement(XElement statement)
    {
        var account = Child(statement, "Acct");
        var currency = Value(account, "Ccy")
                       ?? Descendants(statement, "Amt").Select(a => a.Attribute("Ccy")?.Value).FirstOrDefault(c => c != null);
        if (currency is not { Length: 3 })
            return null;

        var read = new WiseStatement
        {
            Currency = currency.ToUpperInvariant(),
            AccountNumber = Value(account, "Id", "IBAN") ?? Value(account, "Id", "Othr", "Id"),
            HolderName = Value(account, "Ownr", "Nm")
        };

        DateTime? closingDate = null;
        decimal? available = null;
        foreach (var balance in Children(statement, "Bal"))
        {
            var code = Value(balance, "Tp", "CdOrPrtry", "Cd") ?? Value(balance, "Tp", "CdOrPrtry", "Prtry");
            if (SignedAmount(balance) is not { } amount)
                continue;
            switch (code?.ToUpperInvariant())
            {
                case "OPBD" or "PRCD":
                    read.OpeningBalance ??= amount;
                    break;
                case "CLBD":
                    read.ClosingBalance = amount;
                    closingDate = Date(Child(balance, "Dt"));
                    break;
                case "CLAV":
                    available = amount;
                    break;
            }
        }
        read.ClosingBalance ??= available;

        var lines = Children(statement, "Ntry").Select(CamtLine).OfType<WiseStatementLine>().OrderBy(l => l.Date).ToList();
        read.Lines.AddRange(lines);
        read.StartDate = DayOf(Value(statement, "FrToDt", "FrDtTm")) ?? lines.FirstOrDefault()?.Date;
        read.EndDate = DayOf(Value(statement, "FrToDt", "ToDtTm")) ?? closingDate ?? lines.LastOrDefault()?.Date;
        return read;
    }

    private static WiseStatementLine? CamtLine(XElement entry)
    {
        // Only booked entries move the balance; a pending card payment comes in once it is booked.
        var status = Value(entry, "Sts", "Cd") ?? Child(entry, "Sts")?.Value.Trim();
        if (!string.IsNullOrEmpty(status) && !status.Equals("BOOK", StringComparison.OrdinalIgnoreCase))
            return null;
        if (SignedAmount(entry) is not { } amount)
            return null;
        if ((Date(Child(entry, "BookgDt")) ?? Date(Child(entry, "ValDt"))) is not { } date)
            return null;

        var details = Child(Child(entry, "NtryDtls"), "TxDtls");
        var debit = amount < 0;
        // The other party is the payer of money in and the payee of money out.
        var side = debit ? "Cdtr" : "Dbtr";
        var parties = Child(details, "RltdPties");
        var name = Value(parties, side, "Pty", "Nm") ?? Value(parties, side, "Nm");
        var partyAccount = Child(parties, side + "Acct");
        var remittance = Child(details, "RmtInf");
        var unstructured = string.Join(" ", Children(remittance, "Ustrd").Select(e => e.Value.Trim()).Where(v => v.Length > 0));
        var reference = unstructured.Length > 0 ? unstructured : Descendants(remittance, "Ref").Select(e => e.Value.Trim()).FirstOrDefault();

        var description = Value(entry, "AddtlNtryInf") ?? Value(details, "AddtlTxInf") ?? reference ?? name ?? string.Empty;
        var endToEnd = Value(details, "Refs", "EndToEndId");
        var id = Value(entry, "AcctSvcrRef") ?? Value(details, "Refs", "AcctSvcrRef") ?? Value(entry, "NtryRef") ?? Value(details, "Refs", "TxId")
                 ?? (endToEnd is { } e2e && !e2e.Equals("NOTPROVIDED", StringComparison.OrdinalIgnoreCase) ? e2e : null)
                 ?? SyntheticId(date, amount, description);

        var code = Child(entry, "BkTxCd");
        var domain = Value(code, "Domn", "Cd");
        var subFamily = Value(code, "Domn", "Fmly", "SubFmlyCd");
        var proprietary = Value(code, "Prtry", "Cd") ?? string.Empty;
        var isFee = IsFeeText(id, description) || (subFamily != null && FeeSubFamilies.Contains(subFamily.ToUpperInvariant()))
                    || proprietary.Contains("FEE", StringComparison.OrdinalIgnoreCase) || proprietary.Contains("CHARGE", StringComparison.OrdinalIgnoreCase);
        var exchange = Descendants(details, "CcyXchg").FirstOrDefault();
        var isConversion = !isFee && (description.StartsWith("Converted ", StringComparison.OrdinalIgnoreCase)
                                      || proprietary.Contains("CONVERSION", StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(domain, "FORX", StringComparison.OrdinalIgnoreCase)
                                      || (id.StartsWith("BALANCE-", StringComparison.OrdinalIgnoreCase) && exchange != null));

        var (sourceCurrency, sourceAmount, targetCurrency, targetAmount) = Converted(description);
        if (isConversion && sourceCurrency == null && exchange != null)
        {
            sourceCurrency = Value(exchange, "SrcCcy")?.ToUpperInvariant();
            targetCurrency = Value(exchange, "TrgtCcy")?.ToUpperInvariant();
            var amounts = Descendants(Child(details, "AmtDtls"), "Amt")
                .Select(a => (Currency: a.Attribute("Ccy")?.Value.ToUpperInvariant(), Value: ParseAmount(a.Value)))
                .ToList();
            sourceAmount = amounts.FirstOrDefault(a => a.Currency == sourceCurrency).Value;
            targetAmount = amounts.FirstOrDefault(a => a.Currency == targetCurrency).Value;
        }

        return new WiseStatementLine
        {
            Id = id,
            Date = date,
            Time = MomentOf(Value(entry, "BookgDt", "DtTm")),
            Amount = amount,
            Fees = IncludedCharges(entry) ?? IncludedCharges(details) ?? 0m,
            Description = description,
            Reference = reference,
            CounterpartyName = name,
            CounterpartyAccount = Value(partyAccount, "Id", "IBAN") ?? Value(partyAccount, "Id", "Othr", "Id"),
            IsFee = isFee,
            IsConversion = isConversion,
            SourceCurrency = isConversion ? sourceCurrency : null,
            SourceAmount = isConversion ? sourceAmount : null,
            TargetCurrency = isConversion ? targetCurrency : null,
            TargetAmount = isConversion ? targetAmount : null
        };
    }

    /// <summary>An amount with its credit or debit mark, negative for a debit.</summary>
    private static decimal? SignedAmount(XElement element)
    {
        if (ParseAmount(Value(element, "Amt")) is not { } amount)
            return null;
        return string.Equals(Value(element, "CdtDbtInd"), "DBIT", StringComparison.OrdinalIgnoreCase) ? -Math.Abs(amount) : Math.Abs(amount);
    }

    /// <summary>The charges the entry's amount includes, in the newer total or records or the older single amount.</summary>
    private static decimal? IncludedCharges(XElement? holder)
    {
        var charges = Child(holder, "Chrgs");
        if (charges == null)
            return null;
        if (ParseAmount(Value(charges, "TtlChrgsAndTaxAmt")) is { } total)
            return Math.Abs(total);
        var records = Children(charges, "Rcrd")
            .Where(r => !string.Equals(Value(r, "ChrgInclInd"), "false", StringComparison.OrdinalIgnoreCase))
            .Select(r => ParseAmount(Value(r, "Amt")))
            .OfType<decimal>()
            .ToList();
        if (records.Count > 0)
            return records.Sum(Math.Abs);
        return ParseAmount(Value(charges, "Amt")) is { } single ? Math.Abs(single) : null;
    }

    private static DateTime? DayOf(string? text) =>
        text is { Length: >= 10 } && DateTime.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;

    private static DateTime? MomentOf(string? text) =>
        text != null && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var moment) ? moment : null;

    [GeneratedRegex(@"^(BE\d{2}967|[A-Z]{2}\d{2}TRWI)", RegexOptions.IgnoreCase)]
    private static partial Regex WiseIban();

    [GeneratedRegex(@"\b(Wise|TransferWise)\b")]
    private static partial Regex WiseName();

    [GeneratedRegex(@"^(TRANSFER|CARD|BALANCE|DIRECT_DEBIT|BANK_DETAILS_PAYMENT_RETURN|ACCRUAL_CHARGE|FEE|CARD_CASHBACK|ACQUIRING_PAYMENT|MONEY_ADDED)-\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex WiseTransactionId();
}
