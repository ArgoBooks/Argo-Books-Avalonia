using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Sg.SgSampleStaff;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The bakery's whole sample year end to end: October to December worked out by the real engine and approved, then its payments, EZPay file, IR8A and books (design section 3).</summary>
public class SgSampleYearTests
{
    private static readonly DateTime January14 = new(2027, 1, 14);

    // The December EZPay file of design 6, each record without its trailing spaces.
    private static readonly string[] DecemberEzPay =
    [
        "F 201912345KPTE01 0120261231170000FTP.DTL",
        "F0201912345KPTE01 01202612010000014103000000000",
        "F0201912345KPTE01 01202612020000000048000000002",
        "F0201912345KPTE01 01202612030000000009000000001",
        "F0201912345KPTE01 01202612040000000004500000002",
        "F0201912345KPTE01 01202612050000000004000000001",
        "F0201912345KPTE01 01202612100000000000000000000",
        "F0201912345KPTE01 01202612110000000063000000000",
        "F1201912345KPTE01 0120261201S7812345A00000051800000009000000000900000EFARAH RAHMAN",
        "F1201912345KPTE01 0120261202S7812345A00000000260000000000000000000000 FARAH RAHMAN",
        "F1201912345KPTE01 0120261201S8023456B00000038480000005200000000520000ETAN WEI MING",
        "F1201912345KPTE01 0120261204S8023456B00000000030000000000000000000000 TAN WEI MING",
        "F1201912345KPTE01 0120261201S8834567C00000024240000003350000000320000ENURUL HUDA BINTE ISMAIL",
        "F1201912345KPTE01 0120261202S8834567C00000000220000000000000000000000 NURUL HUDA BINTE ISMAIL",
        "F1201912345KPTE01 0120261201S6612345F00000012470000002588900000240000EARJUN S/O RAMASAMY",
        "F1201912345KPTE01 0120261203S6612345F00000000090000000000000000000000 ARJUN S/O RAMASAMY",
        "F1201912345KPTE01 0120261201T0512345Z00000009600000004000000000000000ECHEN MEI LING",
        "F1201912345KPTE01 0120261204T0512345Z00000000015000000000000000000000 CHEN MEI LING",
        "F1201912345KPTE01 0120261201T0412345F00000004440000001200000000000000EDANIEL PEREIRA",
        "F1201912345KPTE01 0120261205T0412345F00000000040000000000000000000000 DANIEL PEREIRA",
        "F9201912345KPTE01 010000021000000001423150",
    ];

    private static readonly string[] Funds = [SgStatutoryCodes.Cdac, SgStatutoryCodes.Ecf, SgStatutoryCodes.Mbmf, SgStatutoryCodes.Sinda];

    private static IEnumerable<PayrollStatutoryLine> Statutory(PayRun run, string code) =>
        run.Lines.SelectMany(l => l.Sg!.Statutory).Where(s => s.Code == code);

    private static decimal Owed(PayRun run, string agency) =>
        run.Lines.SelectMany(l => l.Sg!.Statutory).Where(s => s.AgencyId == agency).Sum(s => s.Employee + s.Employer);

    private static decimal Amount(AccountingTableData data, string label)
    {
        string formatted = data.Rows.Single(r => r.Label == label).Values[0];
        decimal value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()), CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') ? -value : value;
    }

    [Fact]
    public void OctoberAndNovember_GiveDesign32sTotals()
    {
        CompanyData data = SgSampleCompany.Build();

        foreach (DateTime month in new[] { October, November })
        {
            PayRun run = SgSampleCompany.Run(data, month);
            Assert.Equal((PayRunStatus.Approved, "SG-2026", 7), (run.Status, run.RateEditionId, run.Lines.Count));
            Assert.Equal(26_950.00m, run.TotalGross);
            Assert.Equal(8_344m, run.Lines.Sum(l => l.Sg!.CpfTotal));
            Assert.Equal(4_582m, run.Lines.Sum(l => l.Sg!.CpfEmployee));
            Assert.Equal(56.00m, Funds.Sum(code => Statutory(run, code).Sum(s => s.Employee)));
            Assert.Equal(54.38m, Statutory(run, SgStatutoryCodes.Sdl).Sum(s => s.Employer));
            Assert.Equal(-0.38m, Statutory(run, SgStatutoryCodes.SdlRounding).Sum(s => s.Employer));
            Assert.Equal(22_312.00m, run.TotalNetPay);
            Assert.Equal(8_449.50m, Owed(run, SgAgencies.Cpf));
            Assert.Equal(4.50m, Owed(run, SgAgencies.Muis));
        }
    }

    [Theory]
    [InlineData(FarahId, 18_000.00, 9_000.00, 6_000, 5_180, 2_800, 26.00, 11.25, 15_174.00)]
    [InlineData(TanId, 10_400.00, 5_200.00, 5_200, 3_848, 2_080, 3.00, 11.25, 8_317.00)]
    [InlineData(NurulId, 6_550.00, 3_350.00, 3_200, 2_424, 1_310, 22.00, 11.25, 5_218.00)]
    [InlineData(ArjunId, 4_988.90, 2_588.90, 2_400, 1_247, 623, 9.00, 11.25, 4_356.90)]
    [InlineData(ChenId, 4_000.00, 4_000.00, 0, 960, 600, 1.50, 10.00, 3_398.50)]
    [InlineData(DanielId, 1_200.00, 1_200.00, 0, 444, 240, 4.00, 3.00, 956.00)]
    [InlineData(RizalId, 2_221.66, 2_221.66, 0, 0, 0, 6.50, 5.55, 2_215.16)]
    public void December_GivesEachLineOfDesign33(string id, double gross, double ow, int awSubject, int cpf, int cpfEmployee, double fund, double sdl, double net)
    {
        PayRunLine line = SgSampleCompany.Run(SgSampleCompany.Build(), December).Lines.Single(l => l.EmployeeId == id);

        Assert.Equal(Money(gross), line.GrossPay);
        Assert.Equal(Money(ow), line.Sg!.Ow);
        Assert.Equal(awSubject, line.Sg.AwSubject);
        Assert.Equal(((decimal)cpf, (decimal)cpfEmployee), (line.Sg.CpfTotal, line.Sg.CpfEmployee));
        Assert.Equal(Money(fund), line.Sg.Statutory.Where(s => Funds.Contains(s.Code)).Sum(s => s.Employee));
        Assert.Equal(Money(sdl), line.Sg.Statutory.Where(s => s.Code == SgStatutoryCodes.Sdl).Sum(s => s.Employer));
        Assert.Equal(Money(net), line.NetPay);
    }

    // Attribute arguments can't be decimals, so the amounts come in as doubles and are put back to the cent.
    private static decimal Money(double amount) => Math.Round((decimal)amount, 2);

    [Fact]
    public void December_GivesDesign33sTotals_AndIsDueOn14January()
    {
        CompanyData data = SgSampleCompany.Build();
        PayRun december = SgSampleCompany.Run(data, December);

        Assert.Equal((PayRunStatus.Approved, "SG-2026", DecemberPayDate), (december.Status, december.RateEditionId, december.PayDate));
        Assert.Equal((14_103m, 7_653m), (december.Lines.Sum(l => l.Sg!.CpfTotal), december.Lines.Sum(l => l.Sg!.CpfEmployee)));
        Assert.Equal(6_450m, december.Lines.Sum(l => l.Sg!.CpfEmployer));
        Assert.Equal(72.00m, Funds.Sum(code => Statutory(december, code).Sum(s => s.Employee)));
        Assert.Equal(63.55m, Statutory(december, SgStatutoryCodes.Sdl).Sum(s => s.Employer));
        PayrollStatutoryLine rounding = Assert.Single(Statutory(december, SgStatutoryCodes.SdlRounding));
        Assert.Equal(-0.55m, rounding.Employer);
        Assert.Contains(rounding, december.Lines[0].Sg!.Statutory);
        Assert.Equal(47_360.56m, december.TotalGross);
        Assert.Equal(39_635.56m, december.TotalNetPay);
        Assert.Equal(6_513.00m, december.TotalEmployerShare);
        Assert.Equal(53_873.56m, december.TotalCost);

        List<SgDue> owed = [.. SgRemittances.Dues(data, 2026, SgSampleCompany.Rates).Where(d => !d.IsPaid)];
        Assert.Equal([(SgAgencies.Cpf, 14_231.50m), (SgAgencies.Muis, 6.50m)], owed.Select(d => (d.AgencyId, d.Amount)).ToArray());
        Assert.All(owed, d => Assert.Equal((December, January14), (d.WageMonth, d.DueOn)));
        Assert.Equal(
            [("01", 14_103.00m), ("02", 48.00m), ("03", 9.00m), ("04", 4.50m), ("05", 4.00m), ("11", 63.00m)],
            owed[0].ByPaymentCode.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => (c.Key, c.Value)).ToArray());

        // The Pay Runs page's cards: 3 pay runs this year and the gross they paid.
        List<PayRun> thisYear = [.. data.PayRuns.Where(r => SgPayrollService.Stands(r) && r.PayDate.Year == 2026)];
        Assert.Equal((3, 101_260.56m), (thisYear.Count, thisYear.Sum(r => r.TotalGross)));
    }

    [Fact]
    public void DecembersEzPayFile_IsTheStoredCopy()
    {
        SgEzPaySubmission submission = SgEzPayFile.For(SgSampleCompany.Build(), December, new DateTime(2026, 12, 31, 17, 0, 0));

        Assert.Empty(SgEzPayFile.Problems(submission));
        Assert.Equal("201912345KPTE01DEC2026.DTL", SgEzPayFile.FileName(submission));
        Assert.Equal(string.Concat(DecemberEzPay.Select(r => r.PadRight(150) + "\r\n")), SgEzPayFile.Write(submission));
    }

    [Theory]
    [InlineData(FarahId, 108_000, 9_000, 0, 20_400, 97, 194)]
    [InlineData(TanId, 62_400, 5_200, 0, 13_520, 25, 0)]
    [InlineData(NurulId, 38_400, 3_200, 1_800, 8_680, 52, 136)]
    [InlineData(ArjunId, 28_988, 2_400, 0, 5_375, 64, 0)]
    [InlineData(ChenId, 24_000, 0, 0, 2_800, 9, 0)]
    [InlineData(DanielId, 14_400, 0, 0, 2_880, 48, 0)]
    [InlineData(RizalId, 22_021, 0, 0, 0, 18, 38)]
    public void Ir8aFor2026_IsDesign35(string id, int salary, int bonus, int allowances, int employeeCpf, int donations, int mosqueBuildingFund)
    {
        SgIr8aFigures f = SgIr8a.For(SgSampleCompany.Build(), 2026).Single(r => r.EmployeeId == id).Rounded();

        Assert.Equal((salary, bonus, allowances), ((int)f.Salary, (int)f.Bonus, (int)f.Allowances));
        Assert.Equal((employeeCpf, donations, mosqueBuildingFund), ((int)f.EmployeeCpf, (int)f.Donations, (int)f.MosqueBuildingFund));
        Assert.Equal(0m, f.DirectorFees + f.Commission + f.LumpSum + f.LossOfOffice + f.Pension + f.BenefitsInKind + f.ExcessCpf);
        Assert.False(f.OnIr21);
    }

    [Fact]
    public void Ir8aFor2026_KeepsTheCentsUntilRounded_AndHasNoProblems()
    {
        CompanyData data = SgSampleCompany.Build();
        IReadOnlyList<SgIr8aFigures> rows = SgIr8a.For(data, 2026);

        Assert.Equal([FarahId, TanId, NurulId, ArjunId, ChenId, DanielId, RizalId], rows.Select(r => r.EmployeeId));
        Assert.Equal(28_988.90m, rows.Single(r => r.EmployeeId == ArjunId).Salary);
        Assert.Equal(22_021.66m, rows.Single(r => r.EmployeeId == RizalId).Salary);
        Assert.Equal((96.50m, 193.50m), (rows[0].Donations, rows[0].MosqueBuildingFund));
        Assert.Equal((51.50m, 135.50m), (rows[2].Donations, rows[2].MosqueBuildingFund));
        Assert.Equal(319_810.56m, rows.Sum(r => r.TotalPay));
        Assert.Empty(SgIr8a.Problems(data, 2026));
    }

    [Fact]
    public void OwingOn31December_IsDecembersPayments_AndNothingOnceTheyAreRecorded()
    {
        CompanyData data = SgSampleCompany.Build();

        Assert.Equal(14_238.00m, PayrollBooks.OwingAsOf(data, DecemberPayDate).Sum(o => o.Amount));

        SgSampleCompany.PayCpfAndMuis(data, December, January14);

        Assert.Equal(0m, PayrollBooks.OwingAsOf(data, January14).Sum(o => o.Amount));
        Assert.DoesNotContain(SgRemittances.Dues(data, 2026, SgSampleCompany.Rates), d => !d.IsPaid);
    }

    [Fact]
    public void IncomeStatementForTheFourthQuarter_CountsGrossPlusEmployerCpfAndSdl()
    {
        CompanyData data = SgSampleCompany.Build();
        SgSampleCompany.PayCpfAndMuis(data, December, January14);
        // The report shows Singapore dollars only once exchange rates for them are loaded, so the amounts are kept in US dollars to read the same on every machine.
        data.Settings.Localization.Currency = "USD";

        AccountingTableData income = new AccountingReportDataService(data, new ReportFilters { StartDate = October, EndDate = new DateTime(2026, 12, 31) })
            .GetReportData(AccountingReportType.IncomeStatement);

        // Employer CPF 3,762 + 3,762 + 6,450 and SDL 54 + 54 + 63.
        decimal wages = Amount(income, "Wages and Salaries"), employer = Amount(income, "Employer Payroll Contributions");
        Assert.Equal((101_260.56m, 13_974m + 171m), (wages, employer));
        Assert.Equal(115_405.56m, wages + employer);
    }
}
