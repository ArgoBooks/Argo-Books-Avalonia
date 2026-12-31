using System.Text;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Czech;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Statement downloads laid out as the Czech banks and the ČBA describe them, with made-up names and account numbers that pass the ČNB check.</summary>
public class CzechBankStatementTests : IDisposable
{
    private static readonly Encoding Windows1250 = CodePagesEncodingProvider.Instance.GetEncoding(1250)!;

    private readonly List<string> _files = [];

    public void Dispose()
    {
        foreach (var f in _files)
        {
            try { File.Delete(f); } catch { /* best effort */ }
        }
    }

    private string Write(string extension, byte[] content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cz-{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, content);
        _files.Add(path);
        return path;
    }

    private static string Iban(string prefix, string number, string bank) =>
        CzechBankAccounts.Iban(new CzechBankAccount(prefix.PadLeft(6, '0'), number.PadLeft(10, '0'), bank));

    private static (DateTime, decimal) DateAndAmount(BankStatementLine line) => (line.Date, line.Amount);

    private static (string?, string?, string?, string?, string?) Party(BankStatementLine line) =>
        (line.CounterpartyName, line.CounterpartyAccount, line.VariableSymbol, line.ConstantSymbol, line.SpecificSymbol);

    // --- camt.053 ---

    [Fact]
    public void CbaSampleStatement_ReadsEveryBookedEntryWithItsSymbolsAndOtherAccount()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "CzechBanks", "cba-camt053-vypis-sample.xml");

        var statement = CzechBankStatements.Read(path);

        Assert.NotNull(statement);
        Assert.Equal(CzechStatementFormat.Camt053, statement.Format);
        Assert.Equal("Česká spořitelna", statement.BankName);
        Assert.Equal("camt.053 XML", statement.FormatName);
        Assert.Equal("1-2345678991/0800", statement.Account);
        Assert.Equal(
            [(new DateTime(2026, 5, 6), 2000.00m), (new DateTime(2026, 5, 6), -500.00m), (new DateTime(2026, 5, 6), 150.00m)],
            statement.Lines.Select(DateAndAmount));
        Assert.Equal(("Firma ABC sro", "1234567890/0800", "1234567890", "0308", "123"), Party(statement.Lines[0]));
        Assert.Equal((null, "NL89370400440532013000", null, null, null), Party(statement.Lines[1]));
        Assert.Equal((null, "DE12500105170648489890", null, null, null), Party(statement.Lines[2]));
        Assert.Equal("NTRY001", statement.Lines[0].RawReference);
    }

    private static string KbCamt(string accountIban) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.02">
          <BkToCstmrStmt>
            <GrpHdr><MsgId>KB20271130</MsgId><CreDtTm>2027-11-30T20:00:00</CreDtTm></GrpHdr>
            <Stmt>
              <Id>214</Id>
              <CreDtTm>2027-11-30T20:00:00</CreDtTm>
              <Acct>
                <Id><IBAN>{accountIban}</IBAN><Othr><Id>0000192000145399</Id></Othr></Id>
                <Ccy>CZK</Ccy>
                <Svcr><FinInstnId><BIC>KOMBCZPP</BIC><Othr><Id>0100</Id></Othr></FinInstnId></Svcr>
              </Acct>
              <Ntry>
                <NtryRef>1</NtryRef>
                <Amt Ccy="CZK">12500.00</Amt>
                <CdtDbtInd>CRDT</CdtDbtInd>
                <RvslInd>false</RvslInd>
                <Sts>BOOK</Sts>
                <BookgDt><Dt>2027-11-02</Dt></BookgDt>
                <ValDt><Dt>2027-11-02</Dt></ValDt>
                <AcctSvcrRef>KB-0001</AcctSvcrRef>
                <NtryDtls><TxDtls>
                  <Refs><PmtInfId>SS19</PmtInfId><InstrId>KS0308</InstrId><EndToEndId>VS2027039</EndToEndId></Refs>
                  <RltdPties>
                    <Dbtr><Nm>Taneční studio Rytmus z.s.</Nm></Dbtr>
                    <DbtrAcct><Id><Othr><Id>0000002400123404</Id></Othr></Id></DbtrAcct>
                  </RltdPties>
                  <RltdAgts><DbtrAgt><FinInstnId><BIC>GIBACZPX</BIC><Othr><Id>0800</Id></Othr></FinInstnId></DbtrAgt></RltdAgts>
                  <RmtInf><Ustrd>Faktura 2027039</Ustrd></RmtInf>
                </TxDtls></NtryDtls>
              </Ntry>
              <Ntry>
                <NtryRef>2</NtryRef>
                <Amt Ccy="CZK">800.00</Amt>
                <CdtDbtInd>DBIT</CdtDbtInd>
                <Sts>INFO</Sts>
                <BookgDt><Dt>2027-11-03</Dt></BookgDt>
              </Ntry>
              <Ntry>
                <NtryRef>3</NtryRef>
                <Amt Ccy="CZK">3450.00</Amt>
                <CdtDbtInd>CRDT</CdtDbtInd>
                <RvslInd>true</RvslInd>
                <Sts>BOOK</Sts>
                <BookgDt><Dt>2027-11-05</Dt></BookgDt>
                <AddtlNtryInf>Storno odchozí úhrady</AddtlNtryInf>
              </Ntry>
            </Stmt>
          </BkToCstmrStmt>
        </Document>
        """;

    [Fact]
    public void KbCamt001_02_TakesTheSymbolsFromItsReferences_AndSkipsEntriesThatAreNotBooked()
    {
        var statement = CzechBankStatements.Read(Encoding.UTF8.GetBytes(KbCamt(Iban("19", "2000145399", "0100"))));

        Assert.NotNull(statement);
        Assert.Equal("Komerční banka", statement.BankName);
        Assert.Equal("19-2000145399/0100", statement.Account);
        Assert.Equal([(new DateTime(2027, 11, 2), 12500.00m), (new DateTime(2027, 11, 5), 3450.00m)], statement.Lines.Select(DateAndAmount));
        Assert.Equal(("Taneční studio Rytmus z.s.", "2400123404/0800", "2027039", "0308", "19"), Party(statement.Lines[0]));
        Assert.Equal("Taneční studio Rytmus z.s. Faktura 2027039", statement.Lines[0].Description);
        Assert.Equal("KB-0001", statement.Lines[0].RawReference);
        Assert.Equal("Storno odchozí úhrady", statement.Lines[1].Description);
    }

    private static string CsobCamt(string accountIban, string body) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.02">
          <BkToCstmrStmt>
            <GrpHdr><MsgId>CSOB</MsgId><CreDtTm>2027-11-30T20:00:00</CreDtTm></GrpHdr>
            <Stmt>
              <Id>1</Id>
              <Acct><Id><IBAN>{accountIban}</IBAN></Id><Ccy>CZK</Ccy><Svcr><FinInstnId><BIC>CEKOCZPP</BIC><Othr><Id>0300</Id></Othr></FinInstnId></Svcr></Acct>
              {body}
            </Stmt>
          </BkToCstmrStmt>
        </Document>
        """;

    [Fact]
    public void CsobMergedDownload_ReadsEveryStatementInTheFile_WithCreditorReferenceSymbols()
    {
        var account = Iban("", "123456702", "0300");
        var first = CsobCamt(account, $"""
            <Ntry>
              <Amt Ccy="CZK">4200.00</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts>BOOK</Sts><BookgDt><Dt>2027-11-03</Dt></BookgDt>
              <NtryDtls><TxDtls>
                <RltdPties>
                  <Dbtr><Nm>Kavarna U Mostu s.r.o.</Nm></Dbtr>
                  <DbtrAcct><Id><IBAN>{Iban("", "2400123404", "0800")}</IBAN></Id><Nm>bezny ucet</Nm></DbtrAcct>
                </RltdPties>
                <RmtInf>
                  <Ustrd>platba faktury</Ustrd>
                  <Strd><CdtrRefInf><Ref>VS:2027040</Ref></CdtrRefInf></Strd>
                  <Strd><CdtrRefInf><Ref>KS:0308</Ref></CdtrRefInf></Strd>
                </RmtInf>
              </TxDtls></NtryDtls>
            </Ntry>
            """);
        var second = CsobCamt(account, """
            <Ntry>
              <Amt Ccy="CZK">950.00</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts>BOOK</Sts><BookgDt><Dt>2027-11-04</Dt></BookgDt>
              <NtryDtls><TxDtls>
                <Refs><EndToEndId>/VS270412/ SS/KS0308</EndToEndId></Refs>
                <RltdPties><Cdtr><Nm>Vinarstvi Horak</Nm></Cdtr><CdtrAcct><Id><Othr><Id>1018765401</Id></Othr></Id></CdtrAcct></RltdPties>
                <RltdAgts><CdtrAgt><FinInstnId><BIC>KOMBCZPP</BIC></FinInstnId></CdtrAgt></RltdAgts>
                <AddtlTxInf>Poplatek 0 Kc</AddtlTxInf>
              </TxDtls></NtryDtls>
            </Ntry>
            """);

        var statement = CzechBankStatements.Read(Encoding.UTF8.GetBytes(first + "\r\n" + second));

        Assert.NotNull(statement);
        Assert.Equal("ČSOB", statement.BankName);
        Assert.Equal("123456702/0300", statement.Account);
        Assert.Equal([(new DateTime(2027, 11, 3), 4200.00m), (new DateTime(2027, 11, 4), -950.00m)], statement.Lines.Select(DateAndAmount));
        Assert.Equal(("Kavarna U Mostu s.r.o.", "2400123404/0800", "2027040", "0308", null), Party(statement.Lines[0]));
        Assert.Equal(("Vinarstvi Horak", "1018765401/0100", "270412", "0308", null), Party(statement.Lines[1]));
        Assert.Equal("Vinarstvi Horak Poplatek 0 Kc", statement.Lines[1].Description);
    }

    [Fact]
    public void AnXmlFileThatIsNoBankStatement_IsNotRead()
    {
        Assert.Null(CzechBankStatements.Read(Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><Invoice><ID>1</ID></Invoice>")));
        Assert.Null(CzechBankStatements.Read(Encoding.UTF8.GetBytes("Date,Description,Amount\r\n2027-11-02,Coffee,-3.50\r\n")));
        Assert.True(CzechBankStatements.IsStatementFile("vypis_CZ6508000000192000145399_202711.xml"));
        Assert.True(CzechBankStatements.IsStatementFile("vypis.GPC"));
        Assert.False(CzechBankStatements.IsStatementFile("vypis.csv"));
    }

    // --- GPC / ABO ---

    private static string Money(long halere) => Math.Abs(halere).ToString("D14") + (halere < 0 ? "-" : "+");

    /// <summary>A 074 record: account, name, old date, balances and turnovers in haléře, statement number and posting date, then whatever the bank adds.</summary>
    private static string Statement(string account, string name, long oldBalance, long newBalance, string date, string after = "") =>
        ("074" + account + name.PadRight(20) + date + Money(oldBalance) + Money(newBalance)
         + "00000000000000" + "0" + "00000000000000" + "0" + "001" + date + after).PadRight(128);

    /// <summary>A 075 record from its fields in the order the layouts give them.</summary>
    private static string Movement(string account, string counter, long halere, char code, string vs, string symbolField, string ss,
        string valuta, string name, string kindOrCurrency, string date) =>
        "075" + account + counter + "0000000000001" + halere.ToString("D12") + code + vs.PadLeft(10, '0') + symbolField
        + ss.PadLeft(10, '0') + valuta + name.PadRight(20) + kindOrCurrency + date;

    private static byte[] Records(Encoding encoding, params string[] records) => encoding.GetBytes(string.Join("\r\n", records) + "\r\n");

    // The 074, 075 and 078 records of the sample in KB's description of its KM format, character for character.
    private const string KbSample074 = "0747258226710500005KLIENT TEST 9       26120100000485720324+00000485725525+000000000000000000000000052010001271201";
    private const string KbSample075 = "07572582267105000057234110730000000122700000000100000000520120000000001050" + "10005580000000001000000ADAMOVSKE STROJIRNY 01501271201";
    private const string KbSample078 = "078Platba za elektrinu za mesic leden.Faktura cislo 89aj456";

    [Fact]
    public void KbSample_ReadsTheInternalAccountOrder_AndTheMessageRecord()
    {
        var statement = CzechBankStatements.Read(Records(Windows1250, KbSample074, KbSample075, KbSample078));

        Assert.NotNull(statement);
        Assert.Equal(CzechStatementFormat.Gpc, statement.Format);
        var line = Assert.Single(statement.Lines);
        Assert.Equal((new DateTime(2001, 12, 27), 52.01m), DateAndAmount(line));
        Assert.Equal(("ADAMOVSKE STROJIRNY", "1107340237/0100", "1", "0558", "1"), Party(line));
        Assert.Equal("ADAMOVSKE STROJIRNY Platba za elektrinu za mesic leden.Faktura cislo 89aj456", line.Description);
        // Without the IBAN part after the date nothing in these records names the bank.
        Assert.Null(statement.BankName);
        Assert.Equal("500005-2267180257", statement.Account);
    }

    [Fact]
    public void KbSample_IsNamedKomercniBanka_ByTheCompanysOwnAccount()
    {
        var statement = CzechBankStatements.Read(Records(Windows1250, KbSample074, KbSample075), ownAccount: "500005-2267180257/0100");

        Assert.NotNull(statement);
        Assert.Equal("Komerční banka", statement.BankName);
        Assert.Equal("GPC", statement.FormatName);
        Assert.Equal("500005-2267180257/0100", statement.Account);
    }

    [Fact]
    public void KbGpc_NamesItselfInThe074Record_AndCountsFourAsAStornoOfMoneyOut()
    {
        var ibanPart = Iban("500005", "2267180257", "0100")[..8];
        var header = Statement("7258226710500005", "PEKARSTVI NOVAK", 1_000_000, 1_000_000 + 5201 + 10_000 - 2_500, "021127", ibanPart + "MB");
        var records = new[]
        {
            header,
            Movement("7258226710500005", "7234110730000000", 5201, '2', "2027039", "0501000308", "", "000000", "TANECNI STUDIO", "01501", "021127"),
            Movement("7258226710500005", "0000000000000000", 10_000, '4', "", "0000000000", "", "000000", "STORNO", "01501", "021127"),
            Movement("7258226710500005", "0000000000000000", 2_500, '5', "", "0000000000", "", "000000", "STORNO", "01501", "021127")
        };

        var statement = CzechBankStatements.Read(Records(Windows1250, records));

        Assert.NotNull(statement);
        Assert.Equal("Komerční banka", statement.BankName);
        Assert.Equal("500005-2267180257/0100", statement.Account);
        Assert.Equal([52.01m, 100.00m, -25.00m], statement.Lines.Select(l => l.Amount));
        Assert.All(statement.Lines, l => Assert.Equal(new DateTime(2027, 11, 2), l.Date));
        Assert.Equal("1107340237/0100", statement.Lines[0].CounterpartyAccount);
        Assert.Null(statement.Lines[1].CounterpartyName);
    }

    private static string[] CeskaSporitelnaRecords(string account, string studio, string winery) =>
    [
        Statement(account, "PEKARSTVI NOVAK", 1_000_000, 1_000_000 + 1_250_000 - 345_000 + 10_000 - 5_000, "011127"),
        Movement(account, studio, 1_250_000, '2', "2027039", "0008000308", "", "021127", "Taneční studio Rytmu", "01102", "021127"),
        Movement(account, winery, 345_000, '1', "270412", "0001000000", "", "051127", "Vinařství Horák", "01101", "051127"),
        Movement(account, "0000000000000000", 10_000, '3', "", "0000000000", "", "061127", "Storno platby", "01101", "061127"),
        Movement(account, "0000000000000000", 5_000, '4', "", "0000000000", "", "071127", "Storno příjmu", "01102", "071127")
    ];

    [Fact]
    public void CeskaSporitelnaAbo_NumbersItsStornosThreeAndFour_AndReadsWindows1250Names()
    {
        var bytes = Records(Windows1250, CeskaSporitelnaRecords("0000192000145399", "0000002400123404", "0000001018765401"));

        var statement = CzechBankStatements.Read(bytes, ownAccount: "19-2000145399/0800");

        Assert.NotNull(statement);
        Assert.Equal("Česká spořitelna", statement.BankName);
        Assert.Equal("ABO", statement.FormatName);
        Assert.Equal("19-2000145399/0800", statement.Account);
        Assert.Equal(
            [
                (new DateTime(2027, 11, 2), 12_500.00m), (new DateTime(2027, 11, 5), -3_450.00m),
                (new DateTime(2027, 11, 6), 100.00m), (new DateTime(2027, 11, 7), -50.00m)
            ],
            statement.Lines.Select(DateAndAmount));
        Assert.Equal(("Taneční studio Rytmu", "2400123404/0800", "2027039", "0308", null), Party(statement.Lines[0]));
        Assert.Equal(("Vinařství Horák", "1018765401/0100", "270412", null, null), Party(statement.Lines[1]));
        Assert.Equal((null, null, null, null, null), Party(statement.Lines[2]));
        Assert.Equal("Storno platby", statement.Lines[2].Description);
    }

    [Fact]
    public void CeskaSporitelnaAbo_InTheInternalAccountOrder_IsReadWithoutTheCompanysAccount()
    {
        // 9394200015000019 is 19-2000145399 and 4402240013000000 is 2400123404 in the order C0C8C9C6C1C2C3C4C5C7P1P2P3P4P5P6.
        var bytes = Records(Windows1250, CeskaSporitelnaRecords("9394200015000019", "4402240013000000", "1406101875000000"));

        var statement = CzechBankStatements.Read(bytes);

        Assert.NotNull(statement);
        Assert.Equal("Česká spořitelna", statement.BankName);
        Assert.Equal("19-2000145399/0800", statement.Account);
        Assert.Equal("2400123404/0800", statement.Lines[0].CounterpartyAccount);
        Assert.Equal("1018765401/0100", statement.Lines[1].CounterpartyAccount);
    }

    [Fact]
    public void CeskaSporitelnaExtendedAbo_GivesTheWholeMessageAndTheOtherPartysFullName()
    {
        var movement = Movement("0000192000145399", "0000002400123404", 1_250_000, '2', "2027039", "0008000308", "", "021127", "Taneční studio Rytmu", "01102", "021127")
                       + "Faktura 2027039 za kurzy".PadRight(35) + "listopad 2027".PadRight(35) + new string(' ', 70)
                       + new string(' ', 35) + "021127" + new string(' ', 25 + 16 + 15) + "CZK"
                       + "Taneční studio Rytmus z.s.".PadRight(35);
        var bytes = Records(Windows1250, Statement("0000192000145399", "PEKARSTVI NOVAK", 0, 1_250_000, "011127"), movement);

        var statement = CzechBankStatements.Read(bytes);

        Assert.NotNull(statement);
        Assert.Equal("Česká spořitelna", statement.BankName);
        var line = Assert.Single(statement.Lines);
        Assert.Equal("Taneční studio Rytmus z.s.", line.CounterpartyName);
        Assert.Equal("Taneční studio Rytmus z.s. Faktura 2027039 za kurzy listopad 2027", line.Description);
    }

    [Fact]
    public void FioGpc_KeepsAboStornoCodes_AndTheCurrencyCodeLayoutNamesTheBank()
    {
        var records = new[]
        {
            Statement("0000002001234588", "Pekařství Novák", 500_000, 500_000 + 1_250_000 - 345_000 + 2_000 - 1_000, "011127"),
            Movement("0000002001234588", "0000002400123404", 1_250_000, '2', "2027039", "0008000308", "", "000000", "Taneční studio Rytmu", "00203", "021127"),
            Movement("0000002001234588", "0000001018765401", 345_000, '1', "270412", "0001000000", "", "000000", "Vinařství Horák", "00203", "051127"),
            Movement("0000002001234588", "0000000000000000", 2_000, '4', "", "0000000000", "", "000000", "Storno", "00203", "061127"),
            Movement("0000002001234588", "0000000000000000", 1_000, '5', "", "0000000000", "", "000000", "Storno", "00203", "071127")
        };

        var statement = CzechBankStatements.Read(Records(Windows1250, records));

        Assert.NotNull(statement);
        Assert.Equal("Fio banka", statement.BankName);
        Assert.Equal("GPC", statement.FormatName);
        Assert.Equal("2001234588/2010", statement.Account);
        Assert.Equal(
            [
                (new DateTime(2027, 11, 2), 12_500.00m), (new DateTime(2027, 11, 5), -3_450.00m),
                (new DateTime(2027, 11, 6), 20.00m), (new DateTime(2027, 11, 7), -10.00m)
            ],
            statement.Lines.Select(DateAndAmount));
        Assert.Equal(("Taneční studio Rytmu", "2400123404/0800", "2027039", "0308", null), Party(statement.Lines[0]));
    }

    [Fact]
    public void CsobGpc_TakesTheFullNameFrom076_AndTheIbanOfAForeignPaymentFrom078()
    {
        const string account = "0000000123456702";
        var records = new[]
        {
            Statement(account, "PEKARSTVI NOVAK", 0, 420_000 + 251_000 - 9_500, "031127"),
            Movement(account, "0000002400123404", 420_000, '2', "2027040", "0008000308", "", "031127", "KAVARNA U MOSTU S.R.", "00203", "031127"),
            "07600000000017202711030000002000000KAVARNA U MOSTU S.R.O.".PadRight(128),
            ("078" + "Faktura 2027040".PadRight(35) + "listopad".PadRight(35)).PadRight(128),
            Movement(account, "0000000000000000", 251_000, '2', "", "0000000000", "", "041127", "Zahraniční platba", "00203", "041127"),
            "07600000000000000003001013809000000ALPENHOF GMBH".PadRight(128),
            ("078" + "100,00 EUR 25,100000".PadRight(35) + "AT611904300234573201".PadRight(35) + "BKAUATWWXXX").PadRight(128),
            ("079" + "Rechnung 2027041".PadRight(35)).PadRight(128),
            Movement(account, "0000000000000000", 9_500, '5', "", "0000000000", "", "051127", "Storno připsání", "00203", "051127"),
            "07600000000000000003001013809100000Storno".PadRight(128)
        };

        var statement = CzechBankStatements.Read(Encoding.UTF8.GetBytes(string.Join("\r\n", records)));

        Assert.NotNull(statement);
        Assert.Equal("ČSOB", statement.BankName);
        Assert.Equal("123456702/0300", statement.Account);
        Assert.Equal([4_200.00m, 2_510.00m, -95.00m], statement.Lines.Select(l => l.Amount));
        Assert.Equal(("KAVARNA U MOSTU S.R.O.", "2400123404/0800", "2027040", "0308", null), Party(statement.Lines[0]));
        Assert.Equal("KAVARNA U MOSTU S.R.O. Faktura 2027040 listopad", statement.Lines[0].Description);
        Assert.Equal(("ALPENHOF GMBH", "AT611904300234573201", null, null, null), Party(statement.Lines[1]));
        Assert.Equal("ALPENHOF GMBH Zahraniční platba 100,00 EUR 25,100000 Rechnung 2027041", statement.Lines[1].Description);
    }

    [Fact]
    public void AirBankAbo_PutsTheConstantSymbolBeforeTheBankCode_AndTheSepaIbanIn078()
    {
        const string account = "0000001234567805";
        var records = new[]
        {
            Statement(account, "PEKARSTVI NOVAK", 300_000, 300_000 + 1_250_000 - 120_000 + 1_000, "011127"),
            Movement(account, "0000002400123404", 1_250_000, '2', "2027039", "0308080000", "", "021127", "Taneční studio Rytmu", "01102", "021127"),
            Movement(account, "0000000000000000", 120_000, '1', "", "0000000000", "", "031127", "SEPA platba", "01201", "031127"),
            ("078" + "AT611904300234573201".PadRight(35) + "BKAUATWWXXX".PadRight(35)).PadRight(128),
            ("079" + "E2E-2027-11".PadRight(35) + "Ubytovani".PadRight(35)).PadRight(128),
            Movement(account, "0000000000000000", 1_000, '3', "", "0000000000", "", "041127", "Storno", "01101", "041127")
        };

        var statement = CzechBankStatements.Read(Records(Windows1250, records));

        Assert.NotNull(statement);
        Assert.Equal("Air Bank", statement.BankName);
        Assert.Equal("ABO", statement.FormatName);
        Assert.Equal("1234567805/3030", statement.Account);
        Assert.Equal([12_500.00m, -1_200.00m, 10.00m], statement.Lines.Select(l => l.Amount));
        Assert.Equal(("Taneční studio Rytmu", "2400123404/0800", "2027039", "0308", null), Party(statement.Lines[0]));
        Assert.Equal(("SEPA platba", "AT611904300234573201", null, null, null), Party(statement.Lines[1]));
        Assert.Equal("SEPA platba E2E-2027-11 Ubytovani", statement.Lines[1].Description);
    }

    [Theory]
    [InlineData(1_030_000L, -200.00, "Česká spořitelna")]
    [InlineData(1_070_000L, 200.00, null)]
    public void AStornoCodeFour_IsReadTheWayTheBalancesAddUp(long newBalance, double storno, string? bank)
    {
        var records = new[]
        {
            Statement("0000192000145399", "PEKARSTVI NOVAK", 1_000_000, newBalance, "011127"),
            Movement("0000192000145399", "0000002400123404", 50_000, '2', "2027039", "0008000000", "", "021127", "Taneční studio Rytmu", "01102", "021127"),
            Movement("0000192000145399", "0000000000000000", 20_000, '4', "", "0000000000", "", "031127", "Storno", "01101", "031127")
        };

        var statement = CzechBankStatements.Read(Records(Windows1250, records));

        Assert.NotNull(statement);
        Assert.Equal([500.00m, (decimal)storno], statement.Lines.Select(l => l.Amount));
        Assert.Equal(bank, statement.BankName);
    }

    [Fact]
    public async Task GpcRecordsSavedAsText_AreReadByTheCsvImport()
    {
        var path = Write(".txt", Records(Windows1250, CeskaSporitelnaRecords("0000192000145399", "0000002400123404", "0000001018765401")));
        var parser = new BankStatementImportService();

        var lines = await parser.ParseCsvAsync(path);

        Assert.Equal(4, lines.Count);
        Assert.Equal("Česká spořitelna", parser.RecognizedCzechStatement?.BankName);
    }

    // --- CSV ---

    private const string FioCsv = """"
        accountId;2001234588
        bankId;2010
        currency;CZK
        iban;CZ6220100000002001234588
        bic;FIOBCZPPXXX
        openingBalance;12894,79
        closingBalance;21944,86
        dateStart;01.11.2027
        dateEnd;30.11.2027
        idFrom;25012345678
        idTo;25012345681
        idLastDownload;25012345677

        ID pohybu;Datum;Objem;Měna;Protiúčet;Název protiúčtu;Kód banky;Název banky;KS;VS;SS;Uživatelská identifikace;Zpráva pro příjemce;Typ;Provedl;Upřesnění;Komentář;BIC;ID pokynu;
        25012345678;02.11.2027;12500,00;CZK;2400123404;"Taneční studio Rytmus z.s.";0800;"Česká spořitelna, a.s.";0308;2027039;;;"Faktura 2027039";Bezhotovostní příjem;;;;GIBACZPX;;
        25012345679;05.11.2027;-3450,00;CZK;19-2000145399;"Vinařství Horák";0100;"Komerční banka, a.s.";;270412;;;;Bezhotovostní platba;"Jan Novák";;;;2120891307;
        25012345680;09.11.2027;-49,00;CZK;1231231231;;2010;"Fio banka, a.s.";0558;;; ;;Platba převodem uvnitř banky;"Béďa, ""Trávníček""";;;;2121709706;
        25012345681;30.11.2027;0,07;CZK;;;;;;;;;;Připsaný úrok;;;;;2120891308;
        """";

    [Fact]
    public async Task FioCsv_ReadsItsColumnsByName_AndNamesTheAccountFromTheLinesAboveThem()
    {
        var path = Write(".csv", Encoding.UTF8.GetBytes(FioCsv));
        var parser = new BankStatementImportService();

        var lines = await parser.ParseCsvAsync(path);

        var statement = parser.RecognizedCzechStatement;
        Assert.NotNull(statement);
        Assert.Equal(CzechStatementFormat.FioCsv, statement.Format);
        Assert.Equal("Fio banka", statement.BankName);
        Assert.Equal("CSV", statement.FormatName);
        Assert.Equal("2001234588/2010", statement.Account);
        Assert.Equal(
            [
                (new DateTime(2027, 11, 2), 12_500.00m), (new DateTime(2027, 11, 5), -3_450.00m),
                (new DateTime(2027, 11, 9), -49.00m), (new DateTime(2027, 11, 30), 0.07m)
            ],
            lines.Select(DateAndAmount));
        Assert.Equal(("Taneční studio Rytmus z.s.", "2400123404/0800", "2027039", "0308", null), Party(lines[0]));
        Assert.Equal("Taneční studio Rytmus z.s. Faktura 2027039", lines[0].Description);
        Assert.Equal(("Vinařství Horák", "19-2000145399/0100", "270412", null, null), Party(lines[1]));
        Assert.Equal("Platba převodem uvnitř banky", lines[2].Description);
        Assert.Equal("0558", lines[2].ConstantSymbol);
        Assert.Equal("Připsaný úrok", lines[3].Description);
        Assert.Equal("25012345678", lines[0].RawReference);
    }

    [Fact]
    public async Task KbCsv_HasNoColumnNames_AndIsWindows1250()
    {
        var iban = Iban("19", "2000145399", "0100");
        string Row(string day, string counter, string bank, string name, string amount, string vs, string ks, string message) =>
            $"12.11.2027;19-2000145399;CZK;{iban};Pekařství Novák;{day};214;10.11.2027;2;10000,00;3450,00;12500,00;19050,00;{day};{day};{counter};{bank};{name};{amount};{vs};{ks};;KB-{vs};Příchozí úhrada;;{message};";
        var csv = string.Join("\r\n",
            Row("11.11.2027", "0000002400123404", "0800", "Taneční studio Rytmus", "12500,00", "2027039", "0308", "Faktura 2027039"),
            Row("11.11.2027", "0000001018765401", "0100", "Vinařství Horák", "-3450,00", "270412", "", ""),
            "12.11.2027;19-2000145399;CZK;" + iban + ";Pekařství Novák;12.11.2027;0;11.11.2027;0;19050,00;0,00;0,00;19050,00",
            Row("13.11.2027", "0000002400123404", "0800", "Taneční studio Rytmus", "000000000125000", "2027041", "", ""));
        var path = Write(".csv", Windows1250.GetBytes(csv + "\r\n"));
        var parser = new BankStatementImportService();

        var lines = await parser.ParseCsvAsync(path);

        var statement = parser.RecognizedCzechStatement;
        Assert.NotNull(statement);
        Assert.Equal(CzechStatementFormat.KbCsv, statement.Format);
        Assert.Equal("Komerční banka", statement.BankName);
        Assert.Equal("19-2000145399/0100", statement.Account);
        Assert.Equal(
            [(new DateTime(2027, 11, 11), 12_500.00m), (new DateTime(2027, 11, 11), -3_450.00m), (new DateTime(2027, 11, 13), 1_250.00m)],
            lines.Select(DateAndAmount));
        Assert.Equal(("Taneční studio Rytmus", "2400123404/0800", "2027039", "0308", null), Party(lines[0]));
        Assert.Equal("Taneční studio Rytmus Faktura 2027039", lines[0].Description);
        Assert.Equal("Vinařství Horák", lines[1].Description);
        Assert.Equal("KB-2027039", lines[0].RawReference);
    }

    [Fact]
    public async Task AnOrdinaryCsv_IsNotTakenForACzechOne()
    {
        var path = Write(".csv", Encoding.UTF8.GetBytes("Date,Description,Amount\r\n2027-11-02,Coffee,-3.50\r\n"));
        var parser = new BankStatementImportService();

        var lines = await parser.ParseCsvAsync(path);

        Assert.Null(parser.RecognizedCzechStatement);
        Assert.Equal(-3.50m, Assert.Single(lines).Amount);
    }

    // --- The line model ---

    [Fact]
    public void TheCzechDetails_AreLeftOutOfTheSavedLine_WhenItHasNone()
    {
        var plain = System.Text.Json.JsonSerializer.Serialize(new BankStatementLine { Id = "L1" });
        var czech = System.Text.Json.JsonSerializer.Serialize(new BankStatementLine { Id = "L2", VariableSymbol = "2027039", CounterpartyAccount = "2400123404/0800" });

        Assert.DoesNotContain("variableSymbol", plain);
        Assert.DoesNotContain("counterpartyAccount", plain);
        Assert.Contains("\"variableSymbol\":\"2027039\"", czech);
        Assert.Contains("\"counterpartyAccount\":\"2400123404/0800\"", czech);
    }
}
