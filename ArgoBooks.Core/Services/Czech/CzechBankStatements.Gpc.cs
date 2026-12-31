using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.BankMatching;

namespace ArgoBooks.Core.Services.Czech;

public static partial class CzechBankStatements
{
    private const int GpcLength = 128;

    private sealed record GpcBlock(string Header, List<GpcMovement> Movements);

    private sealed record GpcMovement(string Record, int Length, List<string> Extras);

    /// <summary>GPC or ABO records: a 074 statement record, then a 075 record for each movement with any 076, 078 and 079 records that add to it. Null when the text is not that layout.</summary>
    internal static CzechStatement? ReadGpc(string text, string? ownAccount)
    {
        var records = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(r => r.Trim().Length > 0)
            .ToList();
        if (records.Count < 2 || !GpcStatementRecord().IsMatch(records[0]) || !records.All(r => GpcRecordType().IsMatch(r)))
            return null;

        var blocks = new List<GpcBlock>();
        foreach (var raw in records)
        {
            var record = raw.PadRight(GpcLength);
            switch (record[..3])
            {
                case "074":
                    if (!GpcStatementRecord().IsMatch(raw)) return null;
                    blocks.Add(new GpcBlock(record, []));
                    break;
                case "075":
                    if (!GpcMovementRecord().IsMatch(raw)) return null;
                    blocks[^1].Movements.Add(new GpcMovement(record, raw.TrimEnd().Length, []));
                    break;
                default:
                    if (blocks[^1].Movements.Count > 0)
                        blocks[^1].Movements[^1].Extras.Add(record);
                    break;
            }
        }

        var movements = blocks.SelectMany(b => b.Movements).ToList();
        var stornoFromCodes = StornoCodesFromFile(blocks, movements);
        var (bank, internalOrder) = GpcBankAndOrder(blocks, movements, ownAccount, stornoFromCodes);
        // Česká spořitelna and Air Bank number the stornos 3 and 4, where Fio, KB and ČSOB keep ABO's 4 and 5.
        var csCodes = stornoFromCodes ?? bank is "0800" or "3030";

        var lines = new List<BankStatementLine>();
        foreach (var block in blocks)
        {
            var postingDate = GpcDate(block.Header[108..114]);
            foreach (var movement in block.Movements)
            {
                if (GpcLine(movement, bank, internalOrder, csCodes, postingDate, lines.Count) is { } line)
                    lines.Add(line);
            }
        }

        var (prefix, number) = Account(blocks[0].Header[3..19], internalOrder);
        return new CzechStatement(CzechStatementFormat.Gpc, bank, AccountText(prefix, number, bank), lines);
    }

    private static BankStatementLine? GpcLine(GpcMovement movement, string? bank, bool internalOrder, bool csCodes, DateTime? postingDate, int index)
    {
        var r = movement.Record;
        decimal sign = r[60] switch
        {
            '1' => -1,
            '2' => 1,
            '3' when csCodes => 1,
            '4' => csCodes ? -1 : 1,
            '5' when !csCodes => -1,
            _ => 0
        };
        if (sign == 0) return null;
        var amount = sign * decimal.Parse(r[48..60], CultureInfo.InvariantCulture) / 100m;

        // KB writes one statement for each processing day and gives that day in the 074 record; its 075 date is when the other bank sent the money.
        var date = bank == "0100"
            ? postingDate ?? GpcDate(r[122..128])
            : GpcDate(r[122..128]) ?? GpcDate(r[91..97]) ?? postingDate;
        if (date == null) return null;

        // The constant symbol field holds the other party's bank code too: 00, bank, symbol in the standard, and symbol, bank, 00 at Air Bank.
        var symbolField = r[71..81];
        var (constant, counterBank) = bank == "3030" ? (symbolField[..4], symbolField[4..8]) : (symbolField[6..], symbolField[2..6]);

        string? counterAccount = null;
        var counterDigits = r[19..35];
        if (counterDigits.Any(c => c != '0'))
        {
            var (prefix, number) = Account(counterDigits, internalOrder);
            counterAccount = AccountText(prefix, number, counterBank);
        }

        var shortName = Text(r[97..117]);
        string? fullName = null;
        var messages = new List<string?>();

        // Česká spořitelna's extended ABO goes on past the 128 characters with the full message, the payer's note and the other party's full name.
        if (movement.Length > GpcLength)
        {
            var extended = r.PadRight(540);
            messages.Add(Text(extended[128..268]));
            messages.Add(Text(extended[268..303]));
            fullName = Text(extended[368..403]);
            messages.Add(Text(extended[435..540]));
        }

        string? comment = null;
        var ibanFromMessage = false;
        foreach (var extra in movement.Extras)
        {
            if (extra.StartsWith("076", StringComparison.Ordinal))
            {
                var text = Text(extra[35..]);
                // ČSOB's 076 gives the other party's name in full where the 075 record cuts it at 20 characters.
                if (fullName == null && shortName != null && text != null && text.StartsWith(shortName, StringComparison.OrdinalIgnoreCase))
                    fullName = text;
                else
                {
                    comment ??= text;
                    messages.Add(text);
                }
                continue;
            }

            var body = extra[3..];
            // A SEPA or foreign payment has zeros for the other account in the 075 record and its IBAN, then BIC, in a 078 record.
            var iban = IbanToken().Match(body);
            if (iban.Success && counterAccount == null && extra.StartsWith("078", StringComparison.Ordinal))
            {
                counterAccount = IbanText(iban.Value);
                ibanFromMessage = true;
                body = body[..iban.Index];
            }
            messages.Add(Text(body));
        }

        // For a foreign payment ČSOB's 075 name field says what kind of payment it was, and the other party's name is in the 076 record.
        var name = fullName ?? (ibanFromMessage && comment != null ? comment : shortName);
        var line = NewLine(date.Value, amount, Join([name, shortName, .. messages]), index);
        // Without another account the name field holds what kind of movement it was, such as a card payment or a fee, and not who it was with.
        line.CounterpartyName = counterAccount != null ? name : null;
        line.CounterpartyAccount = counterAccount;
        line.VariableSymbol = Symbol(r[61..71]);
        line.ConstantSymbol = ConstantSymbol(constant);
        line.SpecificSymbol = Symbol(r[81..91]);
        line.RawReference = r[35..48].Trim();
        return line;
    }

    /// <summary>True for Česká spořitelna's storno codes and false for ABO's, when the codes or the balances in the file show which; null when they do not.</summary>
    private static bool? StornoCodesFromFile(List<GpcBlock> blocks, List<GpcMovement> movements)
    {
        var codes = movements.Select(m => m.Record[60]).ToHashSet();
        if (codes.Contains('3')) return true;
        if (codes.Contains('5')) return false;
        if (!codes.Contains('4')) return null;

        // A 4 is a storno of money out for some banks and of money in for others, so the old balance plus the movements has to give the new one.
        var csFits = blocks.All(b => BalanceFits(b, cs: true));
        var aboFits = blocks.All(b => BalanceFits(b, cs: false));
        return csFits == aboFits ? null : csFits;
    }

    private static bool BalanceFits(GpcBlock block, bool cs)
    {
        var h = block.Header;
        if (!long.TryParse(h[45..59], out var oldBalance) || !long.TryParse(h[60..74], out var newBalance)) return false;
        if (h[59] == '-') oldBalance = -oldBalance;
        if (h[74] == '-') newBalance = -newBalance;
        var total = block.Movements.Sum(m =>
        {
            var amount = long.Parse(m.Record[48..60], CultureInfo.InvariantCulture);
            return m.Record[60] switch
            {
                '1' => -amount,
                '2' => amount,
                '3' => cs ? amount : 0,
                '4' => cs ? -amount : amount,
                '5' => cs ? 0 : -amount,
                _ => 0
            };
        });
        return oldBalance + total == newBalance;
    }

    /// <summary>The bank that wrote the file and whether its accounts are in the internal order KB and some Česká spořitelna exports use.</summary>
    private static (string? Bank, bool InternalOrder) GpcBankAndOrder(List<GpcBlock> blocks, List<GpcMovement> movements, string? ownAccount, bool? csCodes)
    {
        // KB writes the start of the account's IBAN, CZ, check digits and bank code, after the 074 record's date.
        var bank = blocks
            .Select(b => b.Header[114..122])
            .Where(part => IbanPart().IsMatch(part))
            .Select(part => part[4..8])
            .FirstOrDefault();

        bool? internalOrder = null;
        if (CzechBankAccounts.Parse(ownAccount) is { } own)
        {
            var digits = blocks[0].Header[3..19];
            if (Account(digits, false) == (own.Prefix, own.Number))
                internalOrder = false;
            else if (Account(digits, true) == (own.Prefix, own.Number))
                internalOrder = true;
            if (internalOrder != null)
                bank ??= own.BankCode;
        }

        if (internalOrder == null)
        {
            // Both orders are read and the one whose check digits add up for more of the accounts wins.
            var accounts = blocks.Select(b => b.Header[3..19])
                .Concat(movements.Select(m => m.Record[19..35]))
                .Where(a => a.Any(c => c != '0'))
                .ToList();
            var standard = accounts.Count(a => Checks(Account(a, false)));
            var internalCount = accounts.Count(a => Checks(Account(a, true)));
            internalOrder = internalCount > standard || (internalCount == standard && bank == "0100");
        }

        bank ??= GpcLayoutBank(blocks, movements, csCodes);
        return (bank, internalOrder.Value);
    }

    /// <summary>The bank whose layout the movements follow, from what the banks' own descriptions of their records differ in; null when they fit more than one.</summary>
    private static string? GpcLayoutBank(List<GpcBlock> blocks, List<GpcMovement> movements, bool? csCodes)
    {
        if (blocks.Any(b => b.Header[114..117] == "FIO")) return "2010";
        if (movements.Count == 0) return null;
        if (movements.Any(m => m.Length > GpcLength)) return "0800";

        // Fio, ČSOB and KB's KM76 write a currency code such as 00203 where the others write the kind of payment, which always starts with 1 or 2.
        if (movements.All(m => m.Record[117..122].All(char.IsAsciiDigit) && m.Record[118] == '0'))
        {
            // ČSOB and KM76 follow every 075 record with a 076 one, which Fio never writes, and KM76 leaves the value date at zeros.
            if (!movements.All(m => m.Extras.Any(e => e.StartsWith("076", StringComparison.Ordinal)))) return "2010";
            return movements.All(m => m.Record[91..97] == "000000") ? "0100" : "0300";
        }

        if (movements.All(m => m.Record[79..81] == "00") && movements.Any(m => m.Record[71..73] != "00"))
            return "3030";

        return csCodes == true ? "0800" : null;
    }

    /// <summary>A 16-digit account as its prefix and number, from the standard order or the internal order C0C8C9C6C1C2C3C4C5C7P1P2P3P4P5P6.</summary>
    private static (string Prefix, string Number) Account(string digits, bool internalOrder) =>
        internalOrder
            ? (digits[10..16], new string([digits[4], digits[5], digits[6], digits[7], digits[8], digits[3], digits[9], digits[1], digits[2], digits[0]]))
            : (digits[..6], digits[6..16]);

    private static bool Checks((string Prefix, string Number) account) =>
        account.Number.Any(c => c != '0') && CzechBankAccounts.Parse($"{account.Prefix}-{account.Number}/0000") != null;

    private static DateTime? GpcDate(string ddmmyy) =>
        DateTime.TryParseExact(ddmmyy, "ddMMyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    [GeneratedRegex(@"^07[4-9]")]
    private static partial Regex GpcRecordType();

    [GeneratedRegex(@"^074\d{16}.{20}\d{20}[+-]\d{14}[+-]")]
    private static partial Regex GpcStatementRecord();

    [GeneratedRegex(@"^075\d{32}.{13}\d{13}")]
    private static partial Regex GpcMovementRecord();

    [GeneratedRegex(@"^CZ\d{2}\d{4}$")]
    private static partial Regex IbanPart();

    [GeneratedRegex(@"\b[A-Z]{2}\d{2}[A-Z0-9]{11,30}\b")]
    private static partial Regex IbanToken();
}
