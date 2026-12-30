using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>The sample shop's Form 138, yearly salary statements and Maharashtra's Professional Tax and welfare fund returns, from its pay runs to December 2026.</summary>
public class IndiaPayrollFilingsTests : IDisposable
{
    internal static readonly DateTime Today = new(2027, 1, 12);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-filings-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    internal IndiaPayrollRateService Rates() => new(new UsCachePlatformService(_cache));

    private IndiaPayrollRateTable Table() => Rates().GetForDate(new DateTime(2026, 4, 1))!;

    /// <summary>The sample shop with its pay runs from April to December recorded and the company details Form 138 needs.</summary>
    internal CompanyData Shop(bool challans = true)
    {
        CompanyData data = IndiaSampleStaff.Company();
        data.Employees.Single(e => e.Id == "EMP-002").India!.Pan = "BQKPK7723L";
        var company = data.Settings.Company;
        company.Name = "Deshmukh Home Furnishings";
        company.Address = "Shop 4, Prabhat Road, Erandwane";
        company.City = "Pune";
        company.ProvinceState = "MH";
        company.PostalCode = "411004";
        company.Email = "deshmukhhome@gmail.com";
        company.Phone = "+91 98220 41876";
        company.BusinessType = CompanyInfo.SoleProprietorship;
        company.India = new CompanyIndia { Pan = "AKXPD4821M", Tan = "PNED12345F" };
        company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "in", Country = "IN", AgencyId = IndiaCompany.GstAgencyId, Number = "27AKXPD4821M1ZM", YearStartMonth = 4, IsHome = true,
            India = new GstRegistrationDetails { LegalName = "Anil Deshmukh" },
        });

        var service = new IndiaPayrollService(new IndiaPayrollEngine(), Rates());
        for (var month = new DateTime(2026, 4, 1); month < new DateTime(2026, 12, 1); month = month.AddMonths(1))
        {
            DateTime end = month.AddMonths(1).AddDays(-1);
            PayRun run = service.CreateDraft(data, end, month, end)!;
            run.Status = PayRunStatus.Approved;
            data.PayRuns.Add(run);
        }

        PayRun december = service.CreateDraft(data, IndiaSampleStaff.PayDate, IndiaSampleStaff.PeriodStart, IndiaSampleStaff.PayDate)!;
        IndiaSampleStaff.EnterDecember(december);
        service.Recalculate(data, december);
        december.Status = PayRunStatus.Approved;
        data.PayRuns.Add(december);

        if (challans)
        {
            IndiaSalaryTdsReturns.RecordChallan(data, new IndiaSalaryTdsChallan { Month = new DateTime(2026, 10, 1), PaidOn = new DateTime(2026, 11, 6), BsrCode = "0510308", ChallanNumber = "00296" });
            IndiaSalaryTdsReturns.RecordChallan(data, new IndiaSalaryTdsChallan { Month = new DateTime(2026, 11, 1), PaidOn = new DateTime(2026, 12, 7), BsrCode = "0510308", ChallanNumber = "00351" });
            IndiaSalaryTdsReturns.RecordChallan(data, new IndiaSalaryTdsChallan { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 6), BsrCode = "0510308", ChallanNumber = "00412" });
        }

        return data;
    }

    [Fact]
    public void OctoberToDecemberReportsPriyasTaxOnEachMonthsChallan()
    {
        CompanyData data = Shop();
        IndiaSalaryTdsReturns.MarkFiled(data, 2026, TdsQuarter.Q2, new DateTime(2026, 10, 27), "482915630988314");

        IndiaSalaryTdsQuarter quarter = IndiaSalaryTdsReturns.Quarter(data, 2026, TdsQuarter.Q3, Today);
        (TdsStatement? statement, IReadOnlyList<IndiaSalaryTdsProblem> problems) = IndiaSalaryTdsReturns.Build(data, 2026, TdsQuarter.Q3);

        Assert.Equal(IndiaSalaryTdsReturnState.Ready, quarter.State);
        Assert.Equal(new DateTime(2027, 1, 31), quarter.Due);
        Assert.Equal(7_51_505m, quarter.SalaryPaid);
        Assert.Equal(24_375m, quarter.TdsTaken);
        Assert.Equal(24_375m, quarter.TdsPaid);
        Assert.Empty(problems);
        Assert.NotNull(statement);
        Assert.Equal(TdsForm.Form138, statement.Form);
        Assert.Equal("482915630988314", statement.PreviousToken);
        Assert.Equal(["00296", "00351", "00412"], statement.Challans.Select(c => c.SerialNumber));
        Assert.All(statement.Challans, c => Assert.Equal(8_125m, c.Tax));
        TdsDeductee priya = Assert.Single(statement.Challans[0].Deductees);
        Assert.Equal(("BQKPK7723L", "1002", 1_25_000m, 8_125m, new DateOnly(2026, 10, 31)), (priya.Pan, priya.SectionCode, priya.Amount, priya.Tax, priya.PaidOn));
        Assert.Empty(TdsStatementWriter.Check(statement, DateOnly.FromDateTime(Today)));
        Assert.Equal("PNED12345F_138_Q3_2026-27.txt", TdsStatementWriter.FileName(statement));
        Assert.Contains("^1002^", Encoding.ASCII.GetString(TdsStatementWriter.Write(statement, DateOnly.FromDateTime(Today))));
    }

    [Fact]
    public void ASecondTdsPaymentInAMonth_GoesOnItsOwnChallan_WithTheRunItPaid()
    {
        CompanyData data = Shop();
        IndiaPayrollRateService rates = Rates();
        var december = new DateTime(2026, 12, 1);
        IndiaAgencyOwed DecembersTds() => IndiaRemittances.ForRuns(data, rates.GetForDate).Single(o => o.AgencyId == "income-tax" && !o.IsPaid && o.PeriodStart == december);
        IndiaRemittances.Record(data, DecembersTds(), new IndiaPaymentDetails(new DateTime(2027, 1, 6), null, "0510308", "00412"));

        PayRun second = new IndiaPayrollService(new IndiaPayrollEngine(), rates).CreateDraft(data, new DateTime(2026, 12, 31), december, new DateTime(2026, 12, 31), ["EMP-002"])!;
        second.Status = PayRunStatus.Approved;
        data.PayRuns.Add(second);
        decimal tax = second.Lines.Single().India!.Statutory.Where(s => s.Code == IndiaStatutoryCodes.Tds).Sum(s => s.Employee);
        Assert.True(tax > 0m);
        IndiaAgencyOwed extra = DecembersTds();
        Assert.Equal([second], extra.Runs);
        IndiaRemittanceRecorded recorded = IndiaRemittances.Record(data, extra, new IndiaPaymentDetails(new DateTime(2027, 1, 7), null, "0510308", "00431"));

        (TdsStatement? statement, IReadOnlyList<IndiaSalaryTdsProblem> problems) = IndiaSalaryTdsReturns.Build(data, 2026, TdsQuarter.Q3);
        Assert.DoesNotContain(problems, p => p.Blocks);
        Assert.Equal(["00296", "00351", "00412", "00431"], statement!.Challans.Select(c => c.SerialNumber));
        Assert.Equal((8_125m, 8_125m), (statement.Challans[2].Tax, Assert.Single(statement.Challans[2].Deductees).Tax));
        Assert.Equal((tax, tax, new DateOnly(2027, 1, 7)), (statement.Challans[3].Tax, Assert.Single(statement.Challans[3].Deductees).Tax, statement.Challans[3].PaidOn));
        Assert.Empty(TdsStatementWriter.Check(statement, DateOnly.FromDateTime(Today)));
        Assert.Equal(24_375m + tax, IndiaSalaryTdsReturns.Quarter(data, 2026, TdsQuarter.Q3, Today).TdsPaid);
        Assert.Equal(["00412", "00431"], IndiaRemittances.ForRuns(data, rates.GetForDate)
            .Where(o => o.AgencyId == "income-tax" && o.IsPaid && o.PeriodStart == december).Select(o => o.Challan!.ChallanNumber));

        IndiaRemittances.Undo(data, recorded);
        Assert.Equal(["00412"], IndiaSalaryTdsReturns.Challans(data, december).Select(c => c.ChallanNumber));
        IndiaSalaryTdsProblem unpaid = Assert.Single(IndiaSalaryTdsReturns.Build(data, 2026, TdsQuarter.Q3).Problems, p => p.Blocks);
        Assert.Equal((IndiaSalaryTdsIssue.NotPaid, december), (unpaid.Issue, unpaid.Month));

        IndiaRemittances.Redo(data, recorded);
        Assert.Equal(["00296", "00351", "00412", "00431"], IndiaSalaryTdsReturns.Build(data, 2026, TdsQuarter.Q3).Statement!.Challans.Select(c => c.SerialNumber));
    }

    [Fact]
    public void MonthsPaidBeforeArgoBooks_GoInTheirQuartersReturn_OnceTheirChallansAreEntered()
    {
        CompanyData data = Shop();
        data.PayRuns.RemoveAll(r => r.PayDate < new DateTime(2026, 7, 1));
        Employee priya = data.Employees.Single(e => e.Id == "EMP-002");
        priya.India!.TaxYears.Add(new IndiaTaxYearDetails
        {
            TaxYear = "2026-27",
            PaidBeforeArgo = [.. new[] { 4, 5, 6 }.Select(m => new IndiaEarlierMonth { Month = new DateTime(2026, m, 1), Gross = 1_25_000m, Tds = 8_125m })],
        });

        IndiaSalaryTdsQuarter april = IndiaSalaryTdsReturns.Quarter(data, 2026, TdsQuarter.Q1, Today);
        Assert.Equal((IndiaSalaryTdsReturnState.NotReady, 3_75_000m, 24_375m, 0m), (april.State, april.SalaryPaid, april.TdsTaken, april.TdsPaid));
        Assert.Equal([new DateTime(2026, 4, 1), new DateTime(2026, 5, 1), new DateTime(2026, 6, 1)],
            april.Problems.Where(p => p.Issue == IndiaSalaryTdsIssue.NoChallan).Select(p => p.Month!.Value));

        foreach ((int month, string serial) in new[] { (4, "00101"), (5, "00142"), (6, "00187") })
        {
            IndiaSalaryTdsReturns.RecordChallan(data, new IndiaSalaryTdsChallan
            {
                Month = new DateTime(2026, month, 1), PaidOn = new DateTime(2026, month + 1, 7), BsrCode = "0510308", ChallanNumber = serial,
            });
        }

        (TdsStatement? statement, IReadOnlyList<IndiaSalaryTdsProblem> problems) = IndiaSalaryTdsReturns.Build(data, 2026, TdsQuarter.Q1);
        Assert.DoesNotContain(problems, p => p.Blocks);
        Assert.Equal(["00101", "00142", "00187"], statement!.Challans.Select(c => c.SerialNumber));
        TdsDeductee first = Assert.Single(statement.Challans[0].Deductees);
        Assert.Equal(("BQKPK7723L", 1_25_000m, 8_125m, new DateOnly(2026, 4, 30), new DateOnly(2026, 4, 30)),
            (first.Pan, first.Amount, first.Tax, first.PaidOn, first.DeductedOn!.Value));
        Assert.Empty(TdsStatementWriter.Check(statement, DateOnly.FromDateTime(Today)));
        Assert.Equal(24_375m, IndiaSalaryTdsReturns.Quarter(data, 2026, TdsQuarter.Q1, Today).TdsPaid);
    }

    [Fact]
    public void JanuaryToMarchWaitsForProteansFormat()
    {
        IndiaSalaryTdsQuarter quarter = IndiaSalaryTdsReturns.Quarter(Shop(), 2026, TdsQuarter.Q4, Today);

        Assert.Equal(IndiaSalaryTdsReturnState.WaitingForFormat, quarter.State);
        Assert.Equal(new DateTime(2027, 5, 31), quarter.Due);
    }

    [Fact]
    public void AMonthWithoutItsChallanStopsTheFile()
    {
        CompanyData data = Shop(challans: false);

        IndiaSalaryTdsQuarter quarter = IndiaSalaryTdsReturns.Quarter(data, 2026, TdsQuarter.Q3, Today);

        Assert.Equal(IndiaSalaryTdsReturnState.NotReady, quarter.State);
        Assert.Equal(0m, quarter.TdsPaid);
        Assert.Equal(
            [new DateTime(2026, 10, 1), new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)],
            quarter.Problems.Where(p => p.Issue == IndiaSalaryTdsIssue.NotPaid).Select(p => p.Month!.Value));
    }

    [Fact]
    public void APaymentWithoutItsBsrCodeIsAskedFor()
    {
        CompanyData data = Shop();
        IndiaSalaryTdsReturns.RecordChallan(data, new IndiaSalaryTdsChallan { Month = new DateTime(2026, 11, 1), PaidOn = new DateTime(2026, 12, 7), ChallanNumber = "00351" });

        IndiaSalaryTdsQuarter quarter = IndiaSalaryTdsReturns.Quarter(data, 2026, TdsQuarter.Q3, Today);

        Assert.Equal(IndiaSalaryTdsReturnState.NotReady, quarter.State);
        IndiaSalaryTdsProblem problem = Assert.Single(quarter.Problems);
        Assert.Equal((IndiaSalaryTdsIssue.NoBsrCode, new DateTime(2026, 11, 1)), (problem.Issue, problem.Month));
    }

    [Fact]
    public void AnEmployeeWithoutAPanIsReportedWithoutOneAndRemarkC()
    {
        CompanyData data = Shop();
        data.Employees.Single(e => e.Id == "EMP-002").India!.Pan = "";

        (TdsStatement? statement, IReadOnlyList<IndiaSalaryTdsProblem> problems) = IndiaSalaryTdsReturns.Build(data, 2026, TdsQuarter.Q3);

        Assert.Equal(IndiaSalaryTdsIssue.EmployeeWithoutPan, Assert.Single(problems).Issue);
        TdsDeductee deductee = statement!.Challans[0].Deductees[0];
        Assert.Equal(("PANNOTAVBL", 'C'), (deductee.Pan, deductee.Remark));
    }

    [Fact]
    public void AFiledQuarterKeepsItsTokenUntilUnmarked()
    {
        CompanyData data = Shop();

        IndiaSalaryTdsReturns.MarkFiled(data, 2026, TdsQuarter.Q1, new DateTime(2026, 7, 28), "4829 1563 0741 206");
        IndiaSalaryTdsQuarter filed = IndiaSalaryTdsReturns.Quarter(data, 2026, TdsQuarter.Q1, Today);
        IndiaSalaryTdsReturns.UnmarkFiled(data, 2026, TdsQuarter.Q1);

        Assert.Equal(IndiaSalaryTdsReturnState.Filed, filed.State);
        Assert.Equal("482915630741206", filed.Filed!.Reference);
        Assert.Null(IndiaSalaryTdsReturns.Filed(data, 2026, TdsQuarter.Q1));
        // April to June has no challans recorded, so once unmarked it asks for them.
        Assert.Equal(IndiaSalaryTdsReturnState.NotReady, IndiaSalaryTdsReturns.Quarter(data, 2026, TdsQuarter.Q1, Today).State);
    }

    [Fact]
    public void AnOpenQuarterIsNotChecked()
    {
        IndiaSalaryTdsQuarter quarter = IndiaSalaryTdsReturns.Quarter(Shop(challans: false), 2026, TdsQuarter.Q3, new DateTime(2026, 12, 20));

        Assert.Equal(IndiaSalaryTdsReturnState.Open, quarter.State);
        Assert.Empty(quarter.Problems);
    }

    [Fact]
    public void PriyasStatementWorksTheYearThroughTheNewRegime()
    {
        CompanyData data = Shop();
        Employee priya = data.Employees.Single(e => e.Id == "EMP-002");

        IndiaSalaryStatement statement = IndiaSalaryStatements.Statement(data, priya, Table(), 2026, IndiaSalaryStatements.MarchPaid(data, 2026));
        IndiaWorksheet worksheet = IndiaSalaryStatements.Worksheet(data, statement);
        IReadOnlyList<string> lines = IndiaWorksheetPdfRenderer.Lines(worksheet);

        Assert.False(statement.Final);
        Assert.Equal(15_00_000m, statement.Salary);
        Assert.Equal(75_000m, statement.Working.StandardDeduction);
        Assert.Equal(14_25_000m, statement.SalaryIncome);
        Assert.Equal(14_25_000m, statement.Working.TaxableIncome);
        Assert.Equal(93_750m, statement.Working.Tax);
        Assert.Equal(3_750m, statement.Working.Cess);
        Assert.Equal(97_500m, statement.Working.TaxForYear);
        Assert.Equal([24_375m, 24_375m, 24_375m, 0m], statement.TdsByQuarter);
        Assert.Contains("A | Opting out of taxation under section 202(1)? | No", lines);
        Assert.Contains("1(a) | Salary under section 16 | 15,00,000", lines);
        Assert.Contains("17 | Tax payable | 97,500", lines);
        Assert.Contains("21 | Net tax payable | 97,500", lines);
        Assert.Contains("Employee's PAN | BQKPK7723L", lines);
        Assert.Equal(new DateTime(2027, 6, 15), IndiaSalaryStatements.Due(2026));
        Assert.True(IndiaWorksheetPdfRenderer.Render([worksheet]).Length > 1000);
    }

    [Fact]
    public void ASettlementsTaxFreeLeavePayIsInTheSalaryAndTakenOffUnderSection19()
    {
        CompanyData data = Shop();
        Employee amit = data.Employees.Single(e => e.Id == "EMP-004");
        amit.India!.UnusedLeaveDays = 6m;
        var settlement = new IndiaFinalSettlement(Rates());
        var lastDay = new DateTime(2027, 1, 15);
        PayRun run = settlement.Draft(data, amit, new IndiaSettlementRequest { LastWorkingDay = lastDay, Reason = IndiaLeavingReason.Resigned, Today = lastDay })!.Run!;
        settlement.Approve(data, run, amit);

        IndiaSalaryStatement statement = IndiaSalaryStatements.Statement(data, amit, Table(), 2026, false);
        IReadOnlyList<string> lines = IndiaWorksheetPdfRenderer.Lines(IndiaSalaryStatements.Worksheet(data, statement));

        // The six days' leave pay of 2,862 is salary, and the 1,800 of it free of tax comes off with the standard deduction.
        Assert.Equal(statement.Components.Sum(c => c.Amount), statement.Salary);
        Assert.Equal(75_000m + 1_800m + statement.Working.ProfessionalTax, statement.Deductions);
        Assert.Equal(statement.Working.Salary - 75_000m - statement.Working.ProfessionalTax, statement.SalaryIncome);
        Assert.Contains("Leave encashment free of tax under section 19(1) | 1,800", lines);
    }

    [Fact]
    public void RetrenchmentCompensationFreeOfTaxIsInTheSalaryAndTakenOffUnderSection19()
    {
        CompanyData data = Shop();
        Employee rahul = data.Employees.Single(e => e.Name == "Rahul Patil");
        var settlement = new IndiaFinalSettlement(Rates());
        var lastDay = new DateTime(2027, 1, 15);
        PayRun run = settlement.Draft(data, rahul, new IndiaSettlementRequest { LastWorkingDay = lastDay, Reason = IndiaLeavingReason.Retrenched, Today = lastDay })!.Run!;
        settlement.Approve(data, run, rahul);

        IndiaSalaryStatement statement = IndiaSalaryStatements.Statement(data, rahul, Table(), 2026, false);
        IReadOnlyList<string> lines = IndiaWorksheetPdfRenderer.Lines(IndiaSalaryStatements.Worksheet(data, statement));

        Assert.Equal(1_56_000m, statement.RetrenchmentTaxFree);
        Assert.Equal(statement.Components.Sum(c => c.Amount), statement.Salary);
        Assert.Contains("Retrenchment compensation free of tax under section 19(1) | 1,56,000", lines);
    }

    [Fact]
    public void TheWelfareFundReturnCoversEachHalfYear()
    {
        CompanyData data = Shop();
        IndiaStateReturns.MarkFiled(data, IndiaPayrollReturnKind.LabourWelfareFund, "MH|Form A-1|2026-06", new DateTime(2026, 7, 28), "");

        IndiaStateReturn lwf = IndiaStateReturns.For(data, Table(), 2026, Today).Single(r => r.Kind == IndiaPayrollReturnKind.LabourWelfareFund);

        Assert.Equal(("MH", "Form A-1"), (lwf.State, lwf.Form));
        Assert.Equal(
            [(new DateTime(2026, 1, 1), new DateTime(2026, 6, 30), new DateTime(2026, 7, 30)), (new DateTime(2026, 7, 1), new DateTime(2026, 12, 31), new DateTime(2027, 1, 30))],
            lwf.Periods.Select(p => (p.Start, p.End, p.Due)));
        Assert.Equal([500m, 500m], lwf.Periods.Select(p => p.Total));
        Assert.NotNull(lwf.Periods[0].Filed);
        Assert.Equal(lwf.Periods[1], lwf.Current);
        Assert.Equal("Labour Welfare Fund return, Maharashtra (Form A-1)", IndiaStateReturns.Title(lwf));
        Assert.Equal("July–December 2026", IndiaStateReturns.Period(lwf.Periods[1]));
    }

    [Fact]
    public void TheProfessionalTaxReturnIsYearlyForASmallEmployer()
    {
        CompanyData data = Shop();

        IndiaStateReturn pt = IndiaStateReturns.For(data, Table(), 2026, Today).Single(r => r.Kind == IndiaPayrollReturnKind.ProfessionalTax);
        IndiaStateReturnPeriod year = Assert.Single(pt.Periods);
        IReadOnlyList<string> lines = IndiaWorksheetPdfRenderer.Lines(IndiaStateReturns.Worksheet(data, pt, year));

        Assert.Equal("Form III", pt.Form);
        Assert.Equal((new DateTime(2026, 3, 1), new DateTime(2027, 2, 28), new DateTime(2027, 3, 15)), (year.Start, year.End, year.Due));
        decimal taken = data.PayRuns.SelectMany(r => r.Lines).SelectMany(l => l.India!.Statutory).Where(s => s.Code == "pt:MH").Sum(s => s.Employee);
        Assert.Equal(taken, year.Employee);
        Assert.Equal(new IndiaBusinessOwnTax("PTEC", 2_500m, new DateTime(2027, 3, 31), true), pt.BusinessTax);
        Assert.Contains("March 2026–February 2027 · due 15-03-2027", lines);
        Assert.Contains("PTEC | 31-03-2027 | 2,500", lines);
    }

    [Fact]
    public void MonthsPaidBeforeArgoBooks_CountInTheStatesReturns()
    {
        CompanyData data = Shop();
        string ptCode = IndiaStatutoryCodes.ProfessionalTax("MH"), lwfCode = IndiaStatutoryCodes.LabourWelfareFund("MH");
        decimal ptTaken = data.PayRuns.SelectMany(r => r.Lines).SelectMany(l => l.India!.Statutory).Where(s => s.Code == ptCode).Sum(s => s.Employee);
        foreach (PayRun run in data.PayRuns.Where(r => r.PayDate < new DateTime(2026, 7, 1)).ToList())
        {
            foreach (PayRunLine line in run.Lines)
            {
                decimal Taken(string code) => line.India!.Statutory.Where(s => s.Code == code).Sum(s => s.Employee);
                IndiaEmployee india = data.Employees.Single(e => e.Id == line.EmployeeId).India!;
                if (india.TaxYear("2026-27") is not { } year)
                    india.TaxYears.Add(year = new IndiaTaxYearDetails { TaxYear = "2026-27" });
                year.PaidBeforeArgo.Add(new IndiaEarlierMonth
                {
                    Month = run.PeriodEnd, Gross = line.GrossPay, ProfessionalTax = Taken(ptCode), LabourWelfareFund = Taken(lwfCode),
                });
            }

            data.PayRuns.Remove(run);
        }

        IReadOnlyList<IndiaStateReturn> returns = IndiaStateReturns.For(data, Table(), 2026, Today);
        IndiaStateReturn pt = returns.Single(r => r.Kind == IndiaPayrollReturnKind.ProfessionalTax);
        Assert.Equal(ptTaken, Assert.Single(pt.Periods).Employee);
        IndiaStateReturn lwf = returns.Single(r => r.Kind == IndiaPayrollReturnKind.LabourWelfareFund);
        Assert.Equal([500m, 500m], lwf.Periods.Select(p => p.Total));
        Assert.Contains("June 2026 | Paid before Argo Books | 500", IndiaWorksheetPdfRenderer.Lines(IndiaStateReturns.Worksheet(data, lwf, lwf.Periods[0])));
    }

    [Fact]
    public void AVoidedAndRedoneRun_CountsOnceInTheProfessionalTaxWorksheet()
    {
        CompanyData data = Shop();
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), Rates());
        PayRun december = data.PayRuns.Single(r => r.PeriodStart == new DateTime(2026, 12, 1));
        service.Void(data, december);
        PayRun again = service.CreateDraft(data, december.PayDate, december.PeriodStart, december.PeriodEnd)!;
        IndiaSampleStaff.EnterDecember(again);
        service.Recalculate(data, again);
        again.Status = PayRunStatus.Approved;
        data.PayRuns.Add(again);

        IndiaStateReturn pt = IndiaStateReturns.For(data, Table(), 2026, Today).Single(r => r.Kind == IndiaPayrollReturnKind.ProfessionalTax);
        IndiaStateReturnPeriod year = Assert.Single(pt.Periods);
        IndiaWorksheet sheet = IndiaStateReturns.Worksheet(data, pt, year);

        Assert.Equal(7_200m, year.Employee);
        Assert.Equal(["₹200 a month|36|7,200", "Total|36|7,200"], sheet.Sections[0].Rows.Select(r => string.Join("|", [r.Label, .. r.Values])));
        Assert.All(sheet.Sections[1].Rows.SkipLast(1), r => Assert.Equal("9", r.Values[0]));
    }

    [Fact]
    public void FilingRecordsDisappearOnceEmpty()
    {
        CompanyData data = Shop();
        IndiaSalaryTdsReturns.UnmarkFiled(data, 2026, TdsQuarter.Q1);
        Assert.NotNull(data.IndiaPayrollFilings);

        foreach (DateTime month in data.IndiaPayrollFilings!.SalaryTdsChallans.Select(c => c.Month).ToList())
        {
            IndiaSalaryTdsReturns.RemoveChallan(data, month);
        }

        Assert.Null(data.IndiaPayrollFilings);
    }
}
