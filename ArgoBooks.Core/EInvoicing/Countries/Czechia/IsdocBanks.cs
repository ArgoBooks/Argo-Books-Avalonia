namespace ArgoBooks.Core.EInvoicing.Czech;

/// <summary>The name and BIC of each Czech bank code, as ISDOC's bank account block asks for them, from the ČNB's Číselník kódů platebního styku, verze 257.</summary>
public static class IsdocBanks
{
    private static readonly IReadOnlyDictionary<string, (string Name, string? Bic)> Codes = new Dictionary<string, (string, string?)>
    {
        ["0100"] = ("Komerční banka, a.s.", "KOMBCZPP"),
        ["0300"] = ("Československá obchodní banka, a. s.", "CEKOCZPP"),
        ["0600"] = ("MONETA Money Bank, a.s.", "AGBACZPP"),
        ["0710"] = ("ČESKÁ NÁRODNÍ BANKA", "CNBACZPP"),
        ["0800"] = ("Česká spořitelna, a.s.", "GIBACZPX"),
        ["2010"] = ("Fio banka, a.s.", "FIOBCZPP"),
        ["2060"] = ("Citfin, spořitelní družstvo", "CITFCZPP"),
        ["2070"] = ("TRINITY BANK a.s.", "MPUBCZPP"),
        ["2100"] = ("ČSOB Hypoteční banka, a.s.", null),
        ["2200"] = ("Peněžní dům, spořitelní družstvo", null),
        ["2220"] = ("Artesa, spořitelní družstvo", "ARTTCZPP"),
        ["2250"] = ("Banka CREDITAS a.s.", "CTASCZ22"),
        ["2600"] = ("Citibank Europe plc, organizační složka", "CITICZPX"),
        ["2700"] = ("UniCredit Bank Czech Republic and Slovakia, a.s.", "BACXCZPP"),
        ["3030"] = ("Air Bank a.s.", "AIRACZPP"),
        ["3060"] = ("PKO BP S.A., Czech Branch", "BPKOCZPP"),
        ["3500"] = ("ING Bank N.V.", "INGBCZPP"),
        ["4300"] = ("Národní rozvojová banka, a.s.", "NROZCZPP"),
        ["5500"] = ("Raiffeisenbank a.s.", "RZBCCZPP"),
        ["5800"] = ("J&T BANKA, a.s.", "JTBPCZPP"),
        ["6000"] = ("PPF banka a.s.", "PMBPCZPP"),
        ["6200"] = ("COMMERZBANK Aktiengesellschaft, pobočka Praha", "COBACZPX"),
        ["6210"] = ("mBank S.A., organizační složka", "BREXCZPP"),
        ["6300"] = ("BNP Paribas S.A., pobočka Česká republika", "GEBACZPP"),
        ["6363"] = ("Partners Banka, a.s.", "PTBNCZPP"),
        ["6600"] = ("Banking Circle S.A., Czech Republic", "BCIRCZ22XXX"),
        ["6700"] = ("Všeobecná úverová banka a.s., pobočka Praha", "SUBACZPP"),
        ["6800"] = ("Sberbank CZ, a.s. v likvidaci", "VBOECZ2X"),
        ["7101"] = ("Penta Bank, a. s., pobočka Česká republika", "PNTBCZPP"),
        ["7910"] = ("Deutsche Bank Aktiengesellschaft Filiale Prag, organizační složka", "DEUTCZPX"),
        ["7950"] = ("Raiffeisen stavební spořitelna a.s.", null),
        ["7960"] = ("ČSOB Stavební spořitelna, a.s.", null),
        ["7970"] = ("MONETA Stavební Spořitelna, a.s.", null),
        ["7990"] = ("Modrá pyramida stavební spořitelna, a.s.", null),
        ["8030"] = ("Volksbank Raiffeisenbank Nordoberpfalz eG pobočka Cheb", "GENOCZ21"),
        ["8040"] = ("Oberbank AG pobočka Česká republika", "OBKLCZ2X"),
        ["8060"] = ("Stavební spořitelna České spořitelny, a.s.", null),
        ["8090"] = ("Česká exportní banka, a.s.", "CZEECZPP"),
        ["8150"] = ("HSBC Continental Europe, Czech Republic", "MIDLCZPP"),
        ["8198"] = ("FAS finance company s.r.o.", "FFCSCZP1"),
        ["8220"] = ("Payment execution s.r.o.", "PAERCZP1"),
        ["8250"] = ("Bank of China (CEE) Ltd. Prague Branch", "BKCHCZPP"),
        ["8255"] = ("Bank of Communications Co., Ltd., Prague Branch odštěpný závod", "COMMCZPP"),
        ["8265"] = ("Industrial and Commercial Bank of China Limited, Prague Branch, odštěpný závod", "ICBKCZPP"),
        ["8500"] = ("Multitude Bank p.l.c.", null),
        ["8610"] = ("Devizová burza a.s.", null),
        ["8620"] = ("Comgate a.s.", null),
        ["8660"] = ("PAYMONT, UAB", null)
    };

    public static string? Name(string bankCode) => Codes.TryGetValue(bankCode, out var bank) ? bank.Name : null;

    public static string? Bic(string bankCode) => Codes.TryGetValue(bankCode, out var bank) ? bank.Bic : null;
}
