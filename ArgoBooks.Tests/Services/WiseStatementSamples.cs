using System.Globalization;
using System.IO.Compression;
using System.Text;
using ArgoBooks.Core.Services.Integrations;

namespace ArgoBooks.Tests.Services;

/// <summary>Wise statement files for Lumen Row Studio Ltd of the feeds design: £18,204.55, €6,911.40 and $2,310.08 on 4 January 2027.</summary>
internal static class WiseStatementSamples
{
    public sealed record Row(string Id, DateTime Date, string Description, decimal Amount, string Currency, string Type = "TRANSFER",
        decimal Fees = 0, string? Payer = null, string? Payee = null, string? Reference = null, string? Merchant = null,
        string? From = null, string? To = null, decimal? ToAmount = null);

    public const decimal EurOpening = 2069.97m;
    public const decimal GbpOpening = 13520.94m;
    public const decimal UsdOpening = 505.08m;

    /// <summary>The euro balance as Wise's accounting (FLAT) statement writes it, with the conversion fee on its own line.</summary>
    public static List<Row> Eur() =>
    [
        new("TRANSFER-9001001", new DateTime(2026, 12, 1), "Received money from Van Doorn Studio B.V. with reference INV-2026-041", 4800.00m, "EUR",
            Payer: "Van Doorn Studio B.V.", Reference: "INV-2026-041"),
        new("CARD-7101", new DateTime(2026, 12, 7), "Card transaction of 71.39 EUR issued by Adobe", -71.39m, "EUR", "CARD", Merchant: "Adobe"),
        new("CARD-7102", new DateTime(2026, 12, 9), "Card transaction of 236.00 EUR issued by Hotel Kanaal Amsterdam", -236.00m, "EUR", "CARD",
            Merchant: "Hotel Kanaal Amsterdam"),
        new("CARD-7103", new DateTime(2026, 12, 10), "Card transaction of 19.40 EUR issued by NS Reizigers", -19.40m, "EUR", "CARD", Merchant: "NS Reizigers"),
        new("BALANCE-5501", new DateTime(2026, 12, 14), "Converted 3,000.00 EUR to 2,583.60 GBP", -3000.00m, "EUR", "CONVERSION",
            From: "EUR", To: "GBP", ToAmount: 2583.60m),
        new("BALANCE-5501", new DateTime(2026, 12, 14), "Wise fee for converting EUR to GBP", -10.86m, "EUR", "CONVERSION"),
        new("TRANSFER-9001002", new DateTime(2026, 12, 15), "Received money from Atelier Brun SARL with reference FA-1187", 2250.00m, "EUR",
            Payer: "Atelier Brun SARL", Reference: "FA-1187"),
        new("CARD-7104", new DateTime(2026, 12, 22), "Card transaction of 57.12 EUR issued by Typewerk Berlin", -57.12m, "EUR", "CARD",
            Merchant: "Typewerk Berlin"),
        new("TRANSFER-9001003", new DateTime(2027, 1, 2), "Received money from Van Doorn Studio B.V. with reference INV-2026-048", 1200.00m, "EUR",
            Payer: "Van Doorn Studio B.V.", Reference: "INV-2026-048"),
        new("CARD-7105", new DateTime(2027, 1, 4), "Card transaction of 13.80 EUR issued by Dropbox", -13.80m, "EUR", "CARD", Merchant: "Dropbox")
    ];

    /// <summary>The euro balance as Wise's one-line-per-transaction (COMPACT) statement writes it: the conversion fee sits inside the conversion's amount.</summary>
    public static List<Row> EurCompact()
    {
        var rows = Eur();
        var conversion = rows.FindIndex(r => r.Description.StartsWith("Converted", StringComparison.Ordinal));
        rows[conversion] = rows[conversion] with { Amount = -3010.86m, Fees = 10.86m };
        rows.RemoveAt(conversion + 1);
        return rows;
    }

    public static List<Row> Gbp() =>
    [
        new("TRANSFER-9001010", new DateTime(2026, 12, 2), "Received money from Harbour & Finch Ltd with reference LR-0093", 3600.00m, "GBP",
            Payer: "Harbour & Finch Ltd", Reference: "LR-0093"),
        new("BALANCE-5501", new DateTime(2026, 12, 14), "Converted 3,000.00 EUR to 2,583.60 GBP", 2583.60m, "GBP", "CONVERSION",
            From: "EUR", To: "GBP", ToAmount: 2583.60m),
        new("TRANSFER-9001011", new DateTime(2026, 12, 18), "Sent money to Priya Nair", -1450.00m, "GBP", Payee: "Priya Nair"),
        new("CARD-7201", new DateTime(2027, 1, 3), "Card transaction of 49.99 GBP issued by Pret A Manger", -49.99m, "GBP", "CARD", Merchant: "Pret A Manger")
    ];

    public static List<Row> Usd() =>
    [
        new("TRANSFER-9001020", new DateTime(2026, 12, 10), "Received money from Northwind Labs Inc with reference LR-0095", 1850.00m, "USD",
            Payer: "Northwind Labs Inc", Reference: "LR-0095"),
        new("CARD-7301", new DateTime(2026, 12, 20), "Card transaction of 45.00 USD issued by Figma", -45.00m, "USD", "CARD", Merchant: "Figma")
    ];

    private static readonly string[] OlderHeader =
    [
        "TransferWise ID", "Date", "Amount", "Currency", "Description", "Payment Reference", "Running Balance", "Exchange From", "Exchange To",
        "Exchange Rate", "Payer Name", "Payee Name", "Payee Account Number", "Merchant", "Card Last Four Digits", "Card Holder Full Name",
        "Attachment", "Note", "Total fees"
    ];

    private static readonly string[] NewerHeader =
    [
        "TransferWise ID", "Date", "Date Time", "Amount", "Currency", "Description", "Payment Reference", "Running Balance", "Exchange From",
        "Exchange To", "Exchange Rate", "Payer Name", "Payee Name", "Payee Account Number", "Merchant", "Card Last Four Digits",
        "Card Holder Full Name", "Attachment", "Note", "Total fees", "Exchange To Amount", "Transaction Type", "Transaction Details Type"
    ];

    /// <summary>The rows as Wise's statement CSV, newest first as Wise lists them, with each line's running balance from the opening balance.</summary>
    public static string Csv(List<Row> rows, decimal opening, bool newer = false)
    {
        var balances = new List<decimal>();
        var balance = opening;
        foreach (var row in rows)
        {
            balance += row.Amount;
            balances.Add(balance);
        }

        var text = new StringBuilder();
        text.AppendLine(string.Join(",", (newer ? NewerHeader : OlderHeader).Select(Quote)));
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var row = rows[i];
            var cells = new Dictionary<string, string?>
            {
                ["TransferWise ID"] = row.Id,
                ["Date"] = row.Date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                ["Date Time"] = row.Date.AddHours(9).AddMinutes(i).ToString("dd-MM-yyyy HH:mm:ss.fff", CultureInfo.InvariantCulture),
                ["Amount"] = Money(row.Amount),
                ["Currency"] = row.Currency,
                ["Description"] = row.Description,
                ["Payment Reference"] = row.Reference,
                ["Running Balance"] = Money(balances[i]),
                ["Exchange From"] = row.From,
                ["Exchange To"] = row.To,
                ["Exchange Rate"] = row.ToAmount is { } got && row.From != null ? (got / 3000.00m).ToString("0.000000", CultureInfo.InvariantCulture) : null,
                ["Payer Name"] = row.Payer,
                ["Payee Name"] = row.Payee,
                ["Merchant"] = row.Merchant,
                ["Card Last Four Digits"] = row.Type == "CARD" ? "4417" : null,
                ["Card Holder Full Name"] = row.Type == "CARD" ? "Mira Okafor" : null,
                ["Total fees"] = Money(row.Fees),
                ["Exchange To Amount"] = row.ToAmount is { } to ? Money(to) : null,
                ["Transaction Type"] = row.Amount < 0 ? "DEBIT" : "CREDIT",
                ["Transaction Details Type"] = row.Type
            };
            text.AppendLine(string.Join(",", (newer ? NewerHeader : OlderHeader).Select(h => Quote(cells.GetValueOrDefault(h) ?? ""))));
        }
        return text.ToString();
    }

    /// <summary>The rows as a CAMT.053 statement the way ISO 20022 lays one out, with Wise Europe's identifier code as the account's bank.</summary>
    public static string Camt(List<Row> rows, string currency, decimal opening, string iban, bool withPending = false)
    {
        var closing = opening + rows.Sum(r => r.Amount);
        var entries = new StringBuilder();
        foreach (var row in rows)
        {
            var debit = row.Amount < 0;
            var party = debit ? row.Payee ?? row.Merchant : row.Payer;
            var side = debit ? "Cdtr" : "Dbtr";
            var fee = row.Description.StartsWith("Wise fee", StringComparison.Ordinal);
            entries.Append($"""
                <Ntry>
                  <NtryRef>{row.Id}</NtryRef>
                  <Amt Ccy="{currency}">{Money(Math.Abs(row.Amount))}</Amt>
                  <CdtDbtInd>{(debit ? "DBIT" : "CRDT")}</CdtDbtInd>
                  <Sts><Cd>BOOK</Cd></Sts>
                  <BookgDt><Dt>{row.Date:yyyy-MM-dd}</Dt></BookgDt>
                  <ValDt><Dt>{row.Date:yyyy-MM-dd}</Dt></ValDt>
                  <AcctSvcrRef>{row.Id}</AcctSvcrRef>
                  <BkTxCd><Domn><Cd>PMNT</Cd><Fmly><Cd>{(fee ? "MCOP" : "RCDT")}</Cd><SubFmlyCd>{(fee ? "CHRG" : "OTHR")}</SubFmlyCd></Fmly></Domn></BkTxCd>
                  <NtryDtls><TxDtls>
                    <Refs><AcctSvcrRef>{row.Id}</AcctSvcrRef><EndToEndId>NOTPROVIDED</EndToEndId></Refs>
                    {(party != null ? $"<RltdPties><{side}><Pty><Nm>{Xml(party)}</Nm></Pty></{side}></RltdPties>" : "")}
                    {(row.Reference != null ? $"<RmtInf><Ustrd>{Xml(row.Reference)}</Ustrd></RmtInf>" : "")}
                  </TxDtls></NtryDtls>
                  <AddtlNtryInf>{Xml(row.Description)}</AddtlNtryInf>
                </Ntry>
                """);
        }
        if (withPending)
        {
            entries.Append($"""
                <Ntry>
                  <Amt Ccy="{currency}">99.00</Amt>
                  <CdtDbtInd>DBIT</CdtDbtInd>
                  <Sts><Cd>PDNG</Cd></Sts>
                  <BookgDt><Dt>2027-01-04</Dt></BookgDt>
                  <AcctSvcrRef>CARD-7999</AcctSvcrRef>
                  <AddtlNtryInf>Card transaction of 99.00 {currency} issued by Still Pending</AddtlNtryInf>
                </Ntry>
                """);
        }

        var start = rows.Min(r => r.Date);
        var end = rows.Max(r => r.Date);
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.10">
              <BkToCstmrStmt>
                <GrpHdr><MsgId>STMT-{currency}-20270104</MsgId><CreDtTm>2027-01-04T08:00:00</CreDtTm></GrpHdr>
                <Stmt>
                  <Id>{currency}-20270104</Id>
                  <CreDtTm>2027-01-04T08:00:00</CreDtTm>
                  <FrToDt><FrDtTm>{start:yyyy-MM-dd}T00:00:00</FrDtTm><ToDtTm>{end:yyyy-MM-dd}T23:59:59</ToDtTm></FrToDt>
                  <Acct>
                    <Id><IBAN>{iban}</IBAN></Id>
                    <Ccy>{currency}</Ccy>
                    <Ownr><Nm>Lumen Row Studio Ltd</Nm></Ownr>
                    <Svcr><FinInstnId><BICFI>TRWIBEB1XXX</BICFI><Nm>Wise Europe SA</Nm></FinInstnId></Svcr>
                  </Acct>
                  <Bal><Tp><CdOrPrtry><Cd>OPBD</Cd></CdOrPrtry></Tp><Amt Ccy="{currency}">{Money(opening)}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>{start:yyyy-MM-dd}</Dt></Dt></Bal>
                  <Bal><Tp><CdOrPrtry><Cd>CLBD</Cd></CdOrPrtry></Tp><Amt Ccy="{currency}">{Money(closing)}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>{end:yyyy-MM-dd}</Dt></Dt></Bal>
                  {entries}
                </Stmt>
              </BkToCstmrStmt>
            </Document>
            """;
    }

    public static WiseStatementFile File(string name, string text) => new(name, Encoding.UTF8.GetBytes(text));

    public static WiseStatementFile Zip(string name, params (string Name, string Text)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (entryName, text) in entries)
            {
                using var stream = zip.CreateEntry(entryName).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        }
        return new WiseStatementFile(name, buffer.ToArray());
    }

    /// <summary>The studio's three balances read from one zip: GBP and USD as CSV, EUR as CAMT.053.</summary>
    public static List<WiseStatement> AllThree()
    {
        var read = WiseStatementReader.Read([
            Zip("statements.zip",
                ("statement_GBP.csv", Csv(Gbp(), GbpOpening)),
                ("statement_EUR.xml", Camt(Eur(), "EUR", EurOpening, "BE71967012344402")),
                ("statement_USD.csv", Csv(Usd(), UsdOpening)))
        ]);
        return read.Statements;
    }

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private static string Xml(string value) => System.Security.SecurityElement.Escape(value)!;
}
