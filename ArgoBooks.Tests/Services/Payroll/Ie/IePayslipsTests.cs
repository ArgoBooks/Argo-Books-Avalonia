using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// Corrib Bakehouse's payslips from design sections 3.2, 3.3 and 9, worked through the real service and built-in edition, and screen IE9.
public class IePayslipsTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-payslips-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IePayrollService Service() => new(rates: new IePayrollRateService(new UsCachePlatformService(_cache)));

    private static CompanyData Company()
    {
        CompanyData data = IeSampleCompany.Company();
        data.Settings.Company.Name = "Corrib Bakehouse Limited";
        data.Settings.Company.Address = "14 Dominick Street Lower";
        data.Settings.Company.City = "Galway";
        data.Settings.Company.PostalCode = "H91 X2R4";
        IeEmployee siobhan = IeSampleCompany.Employee(data, IeSampleCompany.SiobhanId).Ie!;
        siobhan.PaymentMethod = IePaymentMethod.BankTransfer;
        siobhan.Iban = "IE29 AIBK 9311 5212 3456 78";
        return data;
    }

    private static PayRunLine Line(PayRun run, string employeeId) => run.Lines.Single(l => l.EmployeeId == employeeId);

    private static IePayslipAmount Row(IEnumerable<IePayslipAmount> rows, string name) => rows.Single(r => r.Name == name);

    private static int PageCount(byte[] pdf) =>
        int.Parse(Regex.Match(Encoding.Latin1.GetString(pdf), @"/Type\s*/Pages\b.*?/Count\s+(\d+)", RegexOptions.Singleline).Groups[1].Value);

    [Fact]
    public void SiobhansWeekFivePayslipHoldsTheDesignsFigures()
    {
        CompanyData data = Company();
        PayRun week5 = IeSampleCompany.RunWeeks(Service(), data)[4];

        IePayslipFigures slip = IePayslips.For(data, week5, Line(week5, IeSampleCompany.SiobhanId));

        Assert.Equal(("Corrib Bakehouse Limited", "14 Dominick Street Lower, Galway H91 X2R4", "1234567FA"), (slip.EmployerName, slip.EmployerAddress, slip.EmployerNumber));
        Assert.Equal(("Siobhán Walsh", "Baker", "0000003F", "4"), (slip.EmployeeName, slip.JobTitle, slip.Ppsn, slip.EmploymentId));
        Assert.Equal((IeSampleCompany.January29, PayFrequency.Weekly, 2027, 5, 1), (slip.PayDate, slip.Frequency, slip.TaxYear, slip.PeriodNumber, slip.RunSequence));
        Assert.Equal((IePaymentMethod.BankTransfer, "IE29 \u00B7\u00B7\u00B7\u00B7 5678"), (slip.PaymentMethod, slip.MaskedIban));

        Assert.Equal(new[] { new IePayslipAmount(IePay.BasicPay, 650m, 3_250m) }, slip.Pay);
        Assert.Empty(slip.Benefits);
        Assert.Empty(slip.TaxFree);
        Assert.Equal(new IePayslipAmount(IePayslips.GrossPay, 650m, 3_250m), slip.Gross);
        Assert.Equal(
        new[]
        {
            new IePayslipAmount(IePayslips.IncomeTax, 48.26m, 241.30m),
            new IePayslipAmount(IePayslips.Usc, 10.21m, 51.05m),
            new IePayslipAmount(IePayslips.Prsi, 28.28m, 141.40m),
            new IePayslipAmount(IePayslips.MyFutureFund, 9.75m, 48.75m),
        }, slip.Deductions);
        Assert.Equal(new IePayslipAmount(IePayslips.TotalDeductions, 96.50m, 482.50m), slip.Total);
        Assert.Equal(553.50m, slip.NetPay);

        Assert.Equal(("2", IeTaxBasis.Cumulative, (IeEmergencyReason?)null, IeUscStatus.Ordinary), (slip.RpnNumber, slip.Basis, slip.EmergencyReason, slip.UscStatus));
        Assert.Equal(new[] { new IePayslipPrsiWeeks("A1", 1) }, slip.PrsiWeeks);
        Assert.Equal((81.74m, 408.70m, 894.24m, 4_471.20m), (slip.PeriodCredits, slip.CumulativeCredits, slip.PeriodCutOff, slip.CumulativeCutOff));
        Assert.Equal(new[] { new IePayslipAmount(IePayslips.Prsi, 74.10m, 370.50m), new IePayslipAmount(IePayslips.MyFutureFund, 9.75m, 48.75m) }, slip.EmployerPaid);
        Assert.Equal("IE-2027", slip.RateEdition);
    }

    [Fact]
    public void SiobhansWeekFivePayslipPrintsWhatScreenIe9Shows()
    {
        CompanyData data = Company();
        PayRun week5 = IeSampleCompany.RunWeeks(Service(), data)[4];

        IReadOnlyList<string> lines = IePayslipPdfRenderer.Lines(IePayslips.For(data, week5, Line(week5, IeSampleCompany.SiobhanId)));

        Assert.Equal(
        new[]
        {
            "Corrib Bakehouse Limited",
            "14 Dominick Street Lower, Galway H91 X2R4",
            "Employer registration number 1234567FA",
            "PAYSLIP | Week 5, 2027",
            "Employee | Siobhán Walsh",
            "PPSN | 0000003F",
            "Job | Baker",
            "Employment ID | 4",
            "Pay date | 29/01/2027",
            "Pay period | Weekly, week 5",
            "Paid by | Bank transfer, IE29 \u00B7\u00B7\u00B7\u00B7 5678",
            "PAY | This pay | Year to date",
            "Basic pay | 650.00 | 3,250.00",
            "Gross pay | 650.00 | 3,250.00",
            "DEDUCTIONS",
            "Income tax (PAYE) | 48.26 | 241.30",
            "Universal Social Charge | 10.21 | 51.05",
            "PRSI | 28.28 | 141.40",
            "MyFutureFund | 9.75 | 48.75",
            "Total deductions | 96.50 | 482.50",
            "NET PAY | €553.50",
            "TAX DETAILS",
            "RPN 2 · cumulative basis · USC ordinary · PRSI A1, 1 week",
            "Tax credits | 81.74 this week, 408.70 to date",
            "Cut-off | 894.24 this week, 4,471.20 to date",
            "YOUR EMPLOYER ALSO PAID",
            "PRSI 74.10 · MyFutureFund 9.75",
            "Statement of wages under section 4 of the Payment of Wages Act 1991. Rates IE-2027.",
        }, lines);
    }

    [Fact]
    public void TomassFinalPayShowsHisLeaveAndBothPrsiWeeks()
    {
        CompanyData data = Company();
        PayRun week5 = IeSampleCompany.RunWeeks(Service(), data)[4];

        IePayslipFigures slip = IePayslips.For(data, week5, Line(week5, IeSampleCompany.TomasId));

        Assert.Equal(new[] { new IePayslipAmount(IePay.BasicPay, 560m, 2_800m), new IePayslipAmount(IePay.UntakenLeave, 336m, 336m) }, slip.Pay);
        Assert.Equal(new IePayslipAmount(IePayslips.GrossPay, 896m, 3_136m), slip.Gross);
        Assert.Equal(new IePayslipAmount(IePayslips.IncomeTax, 97.46m, 218.50m), Row(slip.Deductions, IePayslips.IncomeTax));
        Assert.Equal(new IePayslipAmount(IePayslips.Usc, 16.69m, 47.63m), Row(slip.Deductions, IePayslips.Usc));
        Assert.Equal(new IePayslipAmount(IePayslips.Prsi, 24.36m, 121.80m), Row(slip.Deductions, IePayslips.Prsi));
        Assert.Equal(new IePayslipAmount(IePayslips.MyFutureFund, 13.44m, 47.04m), Row(slip.Deductions, IePayslips.MyFutureFund));
        Assert.Equal(744.05m, slip.NetPay);
        Assert.Equal(new[] { new IePayslipPrsiWeeks("AL", 1), new IePayslipPrsiWeeks("A0", 1) }, slip.PrsiWeeks);

        IReadOnlyList<string> lines = IePayslipPdfRenderer.Lines(slip);
        Assert.Contains("Annual leave not taken | 336.00 | 336.00", lines);
        Assert.Contains("RPN 4 · cumulative basis · USC ordinary · PRSI AL, 1 week; A0, 1 week", lines);
        Assert.Contains("PRSI 81.98 · MyFutureFund 13.44", lines);
    }

    [Fact]
    public void DarraghsWeekOneBasisShowsThisWeeksCreditsOnlyAndNoTax()
    {
        CompanyData data = Company();
        PayRun week5 = IeSampleCompany.RunWeeks(Service(), data)[4];

        IePayslipFigures slip = IePayslips.For(data, week5, Line(week5, IeSampleCompany.DarraghId));
        IReadOnlyList<string> lines = IePayslipPdfRenderer.Lines(slip);

        Assert.Equal(IeTaxBasis.Week1, slip.Basis);
        Assert.Equal(new IePayslipAmount(IePayslips.IncomeTax, 0m, 0m), Row(slip.Deductions, IePayslips.IncomeTax));
        Assert.Equal(new IePayslipAmount(IePayslips.Usc, 3.98m, 19.90m), Row(slip.Deductions, IePayslips.Usc));
        Assert.Equal(new IePayslipAmount(IePayslips.Prsi, 7.51m, 37.55m), Row(slip.Deductions, IePayslips.Prsi));
        Assert.DoesNotContain(slip.Deductions, d => d.Name == IePayslips.MyFutureFund);
        Assert.Equal(360.51m, slip.NetPay);
        Assert.Contains("RPN 1 · week 1 basis · USC ordinary · PRSI AX, 1 week", lines);
        Assert.Contains("Tax credits | 81.74 this week", lines);
        Assert.Contains("Cut-off | 894.24 this week", lines);
        Assert.Contains("PRSI 34.04", lines);
    }

    [Fact]
    public void AoifesCarShowsUnderBenefitsInsideGrossPayButNotInNetPay()
    {
        CompanyData data = Company();
        PayRun january = IeSampleCompany.January(Service(), data);

        IePayslipFigures slip = IePayslips.For(data, january, Line(january, IeSampleCompany.AoifeId));
        IReadOnlyList<string> lines = IePayslipPdfRenderer.Lines(slip);

        Assert.Equal(new[] { new IePayslipAmount(IePay.BasicPay, 5_000m, 5_000m) }, slip.Pay);
        Assert.Equal(new[] { new IePayslipAmount(IeBenefits.CompanyCar, 337.50m, 337.50m) }, slip.Benefits);
        Assert.Equal(new IePayslipAmount(IePayslips.GrossPay, 5_337.50m, 5_337.50m), slip.Gross);
        Assert.Equal(new IePayslipAmount(IePayslips.TotalDeductions, 1_357.88m, 1_357.88m), slip.Total);
        Assert.Equal(3_642.12m, slip.NetPay);
        Assert.Equal(slip.NetPay, slip.Gross.ThisPay - slip.Benefits.Sum(b => b.ThisPay) - slip.Total.ThisPay);
        Assert.Empty(slip.EmployerPaid);

        Assert.Equal(
        new[]
        {
            "PAY | This pay | Year to date",
            "Basic pay | 5,000.00 | 5,000.00",
            "Benefits (not paid to you)",
            "Company car | 337.50 | 337.50",
            "Gross pay | 5,337.50 | 5,337.50",
        }, lines.SkipWhile(l => !l.StartsWith("PAY |", StringComparison.Ordinal)).Take(5));
        Assert.Contains("PAYSLIP | January 2027", lines);
        Assert.Contains("Pay period | Monthly, January", lines);
        Assert.Contains("RPN 3 · cumulative basis · USC ordinary · PRSI S1, 5 weeks", lines);
        Assert.Contains(IePayslipPdfRenderer.BenefitsNote, lines);
        Assert.DoesNotContain(IePayslipPdfRenderer.EmployerTitle, lines);
    }

    [Fact]
    public void CiansPayslipItemisesHisPrsaAndLptAndWhatTheEmployerAdded()
    {
        CompanyData data = Company();
        PayRun january = IeSampleCompany.January(Service(), data);

        IePayslipFigures slip = IePayslips.For(data, january, Line(january, IeSampleCompany.CianId));
        IReadOnlyList<string> lines = IePayslipPdfRenderer.Lines(slip);

        Assert.Equal(
        new[]
        {
            new IePayslipAmount(IePayslips.IncomeTax, 358.33m, 358.33m),
            new IePayslipAmount(IePayslips.Usc, 72.24m, 72.24m),
            new IePayslipAmount(IePayslips.Prsi, 163.13m, 163.13m),
            new IePayslipAmount(IePayslips.Lpt, 45m, 45m),
            new IePayslipAmount(IePayrollEngine.PrsaName, 187.50m, 187.50m),
        }, slip.Deductions);
        Assert.Equal(826.20m, slip.Total.ThisPay);
        Assert.Equal(2_923.80m, slip.NetPay);
        Assert.Equal(new[] { new IePayslipAmount(IePayslips.Prsi, 427.50m, 427.50m), new IePayslipAmount(IePayrollEngine.PrsaName, 112.50m, 112.50m) }, slip.EmployerPaid);
        Assert.Contains("Local Property Tax | 45.00 | 45.00", lines);
        Assert.Contains("PRSA | 187.50 | 187.50", lines);
        Assert.Contains("Tax credits | 354.17 this month, 354.17 to date", lines);
        Assert.Contains("Cut-off | 3,875.00 this month, 3,875.00 to date", lines);
        Assert.Contains("PRSI 427.50 · PRSA 112.50", lines);
    }

    [Fact]
    public void NiamhsEmergencyTaxShowsThisMonthOnlyAndSaysWhy()
    {
        CompanyData data = Company();
        PayRun january = IeSampleCompany.January(Service(), data);

        IePayslipFigures slip = IePayslips.For(data, january, Line(january, IeSampleCompany.NiamhId));
        IReadOnlyList<string> lines = IePayslipPdfRenderer.Lines(slip);

        Assert.Equal((IeTaxBasis.Emergency, (IeEmergencyReason?)IeEmergencyReason.FirstJobNotRegistered, (string?)null), (slip.Basis, slip.EmergencyReason, slip.RpnNumber));
        Assert.Equal(new[] { new IePayslipAmount(IePay.BasicPay, 2_142.86m, 2_142.86m) }, slip.Pay);
        Assert.Equal(new IePayslipAmount(IePayslips.IncomeTax, 428.57m, 428.57m), Row(slip.Deductions, IePayslips.IncomeTax));
        Assert.Equal(new IePayslipAmount(IePayslips.Usc, 171.43m, 171.43m), Row(slip.Deductions, IePayslips.Usc));
        Assert.Equal(new IePayslipAmount(IePayslips.Prsi, 93.21m, 93.21m), Row(slip.Deductions, IePayslips.Prsi));
        Assert.Equal(1_449.65m, slip.NetPay);
        Assert.Contains("Emergency basis · USC at 8% · PRSI AL, 4 weeks", lines);
        Assert.Contains("Cut-off | 3,875.00 this month", lines);
        Assert.Contains("Emergency tax: Revenue hasn't issued an RPN for this job yet.", lines);
        Assert.Contains("PRSI 196.07", lines);
    }

    [Fact]
    public void NiamhsFebruaryRefundShowsAsNegativeFiguresAndTheYearToDateNetsThemOff()
    {
        CompanyData data = Company();
        IePayrollService service = Service();
        IeSampleCompany.January(service, data);
        IeSampleCompany.Employee(data, IeSampleCompany.NiamhId).Ie!.Rpn = IeSampleCompany.Rpn("6", "0000009R", "8", importedAt: new DateTime(2027, 2, 19, 9, 0, 0));
        PayRun february = IeSampleCompany.Approve(service, data, service.CreateDraft(data, PayFrequency.Monthly, new DateTime(2027, 2, 26))!);

        IePayslipFigures slip = IePayslips.For(data, february, Line(february, IeSampleCompany.NiamhId));
        IReadOnlyList<string> lines = IePayslipPdfRenderer.Lines(slip);

        // Cumulative month 2: 20% of 5,142.86 less 708.34 of credits is 320.23, so 108.34 of January's 428.57 comes back.
        Assert.Equal(new IePayslipAmount(IePayslips.IncomeTax, -108.34m, 320.23m), Row(slip.Deductions, IePayslips.IncomeTax));
        // USC to date on 5,142.86 against 2,002.00 and 5,050.00: 10.01 + 60.96 + 2.79 = 73.76, so 97.67 of January's 171.43 comes back.
        Assert.Equal(new IePayslipAmount(IePayslips.Usc, -97.67m, 73.76m), Row(slip.Deductions, IePayslips.Usc));
        Assert.Contains("Income tax (PAYE) | -108.34 | 320.23", lines);
        Assert.Contains("Universal Social Charge | -97.67 | 73.76", lines);
        Assert.Contains("RPN 6 · cumulative basis · USC ordinary · PRSI A1, 4 weeks", lines);
        Assert.Contains("Tax credits | 354.17 this month, 708.34 to date", lines);
        Assert.Equal(slip.NetPay, slip.Gross.ThisPay - slip.Total.ThisPay);
    }

    [Fact]
    public void YearToDateLeavesOutVoidedRunsDraftsAndLaterRunsOnTheSameDay()
    {
        CompanyData data = Company();
        IePayrollService service = Service();
        List<PayRun> weeks = IeSampleCompany.RunWeeks(service, data);
        service.Void(data, weeks[1]);
        PayRun draft = service.CreateSecondRun(data, PayFrequency.Weekly, new DateTime(2027, 1, 22), [IeSampleCompany.SiobhanId])!;
        draft.Lines[0].Ie!.OtherPay.Add(new IeOtherPayItem { Kind = IeOtherPayKind.Bonus, Amount = 200m });
        service.Recalculate(data, draft);
        data.PayRuns.Add(draft);

        PayRun bonus = service.CreateSecondRun(data, PayFrequency.Weekly, IeSampleCompany.January29, [IeSampleCompany.SiobhanId])!;
        bonus.Lines[0].Ie!.OtherPay.Add(new IeOtherPayItem { Kind = IeOtherPayKind.Bonus, Amount = 500m });
        service.Recalculate(data, bonus);
        IeSampleCompany.Approve(service, data, bonus);

        IePayslipFigures first = IePayslips.For(data, weeks[4], Line(weeks[4], IeSampleCompany.SiobhanId));
        Assert.Equal(new[] { new IePayslipAmount(IePay.BasicPay, 650m, 2_600m) }, first.Pay);
        Assert.Equal(new IePayslipAmount(IePayslips.IncomeTax, 48.26m, 193.04m), Row(first.Deductions, IePayslips.IncomeTax));

        IePayslipFigures second = IePayslips.For(data, bonus, Line(bonus, IeSampleCompany.SiobhanId));
        Assert.Equal(2, second.RunSequence);
        Assert.Equal(new[] { new IePayslipAmount(IePay.BasicPay, 0m, 2_600m), new IePayslipAmount(IePay.Bonus, 500m, 500m) }, second.Pay);
        Assert.Equal(new IePayslipAmount(IePayslips.GrossPay, 500m, 3_100m), second.Gross);
        Assert.Contains("Pay period | Weekly, week 5, run 2", IePayslipPdfRenderer.Lines(second));
    }

    [Fact]
    public void TaxFreePayOtherDeductionsAndWhatIsOwedAddUpToTheNetPay()
    {
        CompanyData data = Company();
        Employee siobhan = IeSampleCompany.Employee(data, IeSampleCompany.SiobhanId);
        var line = new PayRunLine
        {
            EmployeeId = siobhan.Id,
            EmployeeName = siobhan.Name,
            Ie = new IePayLine
            {
                Frequency = PayFrequency.Weekly,
                TaxYear = 2027,
                PeriodNumber = 10,
                Basis = IeTaxBasis.Cumulative,
                Items =
                [
                    new IePayItemLine { Kind = IePayItemKind.Salary, Name = IePay.BasicPay, Amount = 650m },
                    new IePayItemLine { Kind = IePayItemKind.RemoteWorking, Name = IePay.RemoteWorking, Amount = 16m },
                    new IePayItemLine { Kind = IePayItemKind.Benefit, Name = IeBenefits.MedicalInsurance, Amount = 30m, IsNotional = true },
                ],
                Deductions =
                [
                    new IeDeductionLine { Kind = IeOtherPayKind.SalarySacrifice, Name = IePay.TravelPassSacrifice, Amount = 25m },
                    new IeDeductionLine { Kind = IeOtherPayKind.Union, Name = IePay.UnionFee, Amount = 5m },
                ],
                CashPay = 650m,
                NotionalPay = 30m,
                GrossPay = 680m,
                Tax = new IeTaxWorking { Tax = 50m },
                Usc = new IeUscWorking { Usc = 10m },
                Prsi = new IePrsiWorking { Employee = 20m, Employer = 50m },
                Recovered = 7m,
                NetPay = 549m,
            },
        };
        var run = new PayRun { Id = "IE-RUN", PayDate = new DateTime(2027, 3, 5), Status = PayRunStatus.Approved, RateEditionId = "IE-2027", Lines = [line] };
        data.PayRuns.Add(run);

        IePayslipFigures slip = IePayslips.For(data, run, line);
        IReadOnlyList<string> lines = IePayslipPdfRenderer.Lines(slip);

        Assert.Equal(new[] { new IePayslipAmount(IePay.RemoteWorking, 16m, 16m) }, slip.TaxFree);
        Assert.Equal(
        new[]
        {
            new IePayslipAmount(IePayslips.IncomeTax, 50m, 50m),
            new IePayslipAmount(IePayslips.Usc, 10m, 10m),
            new IePayslipAmount(IePayslips.Prsi, 20m, 20m),
            new IePayslipAmount(IePay.TravelPassSacrifice, 25m, 25m),
            new IePayslipAmount(IePay.UnionFee, 5m, 5m),
            new IePayslipAmount(IePayslips.OwedFromEarlier, 7m, 7m),
        }, slip.Deductions);
        Assert.Equal(slip.NetPay, slip.Gross.ThisPay - slip.Benefits.Sum(b => b.ThisPay) - slip.Total.ThisPay + slip.TaxFree.Sum(t => t.ThisPay) + slip.OwedCarried);
        Assert.Contains("PAID TAX FREE", lines);
        Assert.Contains("Remote working allowance | 16.00 | 16.00", lines);
        Assert.Contains("Union fee | 5.00 | 5.00", lines);
    }

    [Fact]
    public void EveryWordOnThePayslipGoesThroughTheTranslator()
    {
        CompanyData data = Company();
        PayRun week5 = IeSampleCompany.RunWeeks(Service(), data)[4];

        IReadOnlyList<string> lines = IePayslipPdfRenderer.Lines(IePayslips.For(data, week5, Line(week5, IeSampleCompany.SiobhanId)), new Bracketed());

        Assert.Contains("[PAYSLIP] | [Week 5, 2027]", lines);
        Assert.Contains("[Pay period] | [Weekly, week 5]", lines);
        Assert.Contains("[Paid by] | [Bank transfer], IE29 \u00B7\u00B7\u00B7\u00B7 5678", lines);
        Assert.Contains("[Basic pay] | 650.00 | 3,250.00", lines);
        Assert.Contains("[Income tax (PAYE)] | 48.26 | 241.30", lines);
        Assert.Contains("[RPN 2] · [cumulative basis] · [USC ordinary] · [PRSI [A1, 1 week]]", lines);
        Assert.Contains("[Tax credits] | [81.74 this week, 408.70 to date]", lines);
        Assert.Contains("[Statement of wages under section 4 of the Payment of Wages Act 1991. Rates IE-2027.]", lines);
    }

    [Fact]
    public void ThePayslipsRenderAsOnePagePdfs()
    {
        CompanyData data = Company();
        IePayrollService service = Service();
        PayRun week5 = IeSampleCompany.RunWeeks(service, data)[4];
        PayRun january = IeSampleCompany.January(service, data);

        foreach ((PayRun run, string id) in new[] { (week5, IeSampleCompany.SiobhanId), (week5, IeSampleCompany.TomasId), (january, IeSampleCompany.AoifeId), (january, IeSampleCompany.NiamhId) })
        {
            byte[] pdf = IePayslipPdfRenderer.Render(IePayslips.For(data, run, Line(run, id)));
            Assert.StartsWith("%PDF", Encoding.Latin1.GetString(pdf, 0, 4));
            Assert.Equal(1, PageCount(pdf));
        }

        Assert.Equal(1, PageCount(IePayrollWindows.PayslipPdf(data, week5, Line(week5, IeSampleCompany.SiobhanId))));
    }

    /// <summary>Puts every string it is given in brackets, so a test can see which ones were translated.</summary>
    private sealed class Bracketed : ITranslationProvider
    {
        public string Translate(string text) => $"[{text}]";
    }
}
