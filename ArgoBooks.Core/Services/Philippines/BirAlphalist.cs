using System.Globalization;
using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Philippines;

// Record layout and file naming, RMC 61-2024 Annexes: https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.61-2024%20Annexes.xlsx
/// <summary>
/// The Quarterly Alphalist of Payees that goes with BIR Form 1601-EQ, as the .dat files BIR's Alphalist Data Entry module makes: one for each month
/// of the quarter, a header, a D1 line for each payee and ATC, and a C1 line with the totals.
/// </summary>
public static class BirAlphalist
{
    public const string FormType = "1601EQ";

    /// <summary>The file for one month: TIN, 4-digit branch code, MMYYYY and the form type, such as 00845621900001220261601EQ.DAT.</summary>
    public static string FileName(CompanyData data, DateTime month) =>
        $"{BirDat.CompanyTin(data)}{BirDat.Branch4(BirDat.Ph(data).BranchCode)}{month:MMyyyy}{FormType}.DAT";

    /// <summary>What has to be filled in before the files can be made: the company's TIN and RDO, and each payee's TIN and name.</summary>
    public static IReadOnlyList<BirDatProblem> Problems(CompanyData data, BirWithholdingQuarter quarter)
    {
        var problems = BirDat.CompanyProblems(data).ToList();
        foreach (BirPayee payee in quarter.Payees.Select(p => p.Payee))
        {
            if (!payee.HasTin)
                problems.Add(new BirDatProblem("payee-tin", payee.Name));
            else if (payee.IsIndividual && payee.FirstName.Length == 0)
                problems.Add(new BirDatProblem("payee-first-name", payee.Name));
        }

        return problems;
    }

    /// <summary>The quarter's three monthly files.</summary>
    public static IReadOnlyList<BirDatFile> Files(CompanyData data, BirWithholdingQuarter quarter) =>
        [.. Enumerable.Range(0, 3).Select(m => MonthFile(data, quarter, m))];

    private static BirDatFile MonthFile(CompanyData data, BirWithholdingQuarter quarter, int m)
    {
        DateTime month = quarter.Month(m);
        string tin = BirDat.CompanyTin(data);
        string branch = BirDat.Branch4(BirDat.Ph(data).BranchCode);
        string period = month.ToString("MM/yyyy", CultureInfo.InvariantCulture);
        var lines = new List<string>
        {
            string.Join(",", "HQAP", "H" + FormType, tin, branch, BirDat.Quoted(BirDat.Clean(data.Settings.Company.Name, 50)), period, BirDat.Rdo(data)),
        };

        int sequence = 0;
        decimal income = 0m, withheld = 0m;
        foreach (BirPayeeQuarter payee in quarter.Payees)
        {
            IEnumerable<BirWithheldPayment> paid = quarter.Payments.Where(p => p.SupplierId == payee.Payee.SupplierId && p.Date.Month == month.Month);
            foreach (var atc in paid.GroupBy(p => (p.Atc, p.Rate)).OrderBy(g => g.Key.Atc, StringComparer.Ordinal))
            {
                decimal amount = atc.Sum(p => p.Base);
                decimal tax = atc.Sum(p => p.Tax);
                income += amount;
                withheld += tax;
                BirPayee who = payee.Payee;
                lines.Add(string.Join(",", "D1", FormType, (++sequence).ToString(CultureInfo.InvariantCulture), who.Tin, BirDat.Branch4(who.Branch),
                    BirDat.Quoted(BirDat.Clean(who.RegisteredName, 50)), BirDat.Quoted(BirDat.Clean(who.LastName, 30)),
                    BirDat.Quoted(BirDat.Clean(who.FirstName, 30)), BirDat.Quoted(BirDat.Clean(who.MiddleName, 30)),
                    period, atc.Key.Atc, BirDat.Amount(atc.Key.Rate), BirDat.Amount(amount), BirDat.Amount(tax)));
            }
        }

        lines.Add(string.Join(",", "C1", FormType, tin, branch, period, BirDat.Amount(income), BirDat.Amount(withheld)));
        return new BirDatFile(FileName(data, month), lines);
    }
}
