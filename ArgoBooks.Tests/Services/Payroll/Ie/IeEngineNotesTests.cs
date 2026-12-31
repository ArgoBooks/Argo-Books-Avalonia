using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// The review's blocks and warnings, raised by the real engine and service on the sample company with one thing changed.
public class IeEngineNotesTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-notes-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IePayrollService Service() => new(rates: new IePayrollRateService(new UsCachePlatformService(_cache)));

    private IReadOnlyList<IeNote> MonthlyNotes(CompanyData data, Action<PayRun>? change = null)
    {
        IePayrollService service = Service();
        PayRun run = service.CreateDraft(data, PayFrequency.Monthly, IeSampleCompany.January29)!;
        if (change != null)
        {
            change(run);
            service.Recalculate(data, run);
        }

        return service.Notes;
    }

    private IReadOnlyList<IeNote> WeeklyNotes(CompanyData data, decimal darraghHours = 24m)
    {
        IePayrollService service = Service();
        PayRun run = service.CreateDraft(data, PayFrequency.Weekly, IeSampleCompany.January29)!;
        run.Lines.Single(l => l.EmployeeId == IeSampleCompany.DarraghId).Ie!.Hours = darraghHours;
        service.Recalculate(data, run);
        return service.Notes;
    }

    private static IeNote Blocking(IReadOnlyList<IeNote> notes, IeNoteKind kind) => Assert.Single(notes, n => n.Kind == kind && n.Blocks);

    [Fact]
    public void NoEmployerNumberBlocksTheRun()
    {
        CompanyData data = IeSampleCompany.Company();
        data.Settings.Company.IePayroll!.EmployerRegistrationNumber = string.Empty;

        Assert.Equal(string.Empty, Blocking(MonthlyNotes(data), IeNoteKind.NoEmployerNumber).EmployeeId);
    }

    [Fact]
    public void APpsnWithTheWrongCheckLetterBlocks()
    {
        CompanyData data = IeSampleCompany.Company();
        IeSampleCompany.Employee(data, IeSampleCompany.CianId).Ie!.Ppsn = "0000002A";

        Assert.Equal(IeSampleCompany.CianId, Blocking(MonthlyNotes(data), IeNoteKind.BadPpsnCheckLetter).EmployeeId);
    }

    [Fact]
    public void AMissingEmploymentIdBlocks()
    {
        CompanyData data = IeSampleCompany.Company();
        IeSampleCompany.Employee(data, IeSampleCompany.CianId).Ie!.EmploymentId = string.Empty;

        Assert.Equal(IeSampleCompany.CianId, Blocking(MonthlyNotes(data), IeNoteKind.MissingEmploymentId).EmployeeId);
    }

    [Fact]
    public void AnRpnOlderThanTheLastImportForSomeoneElseBlocks()
    {
        CompanyData data = IeSampleCompany.Company();
        IeSampleCompany.Employee(data, IeSampleCompany.CianId).Ie!.Rpn!.ImportedAt = new DateTime(2027, 1, 20, 9, 0, 0);

        IeNote stale = Blocking(MonthlyNotes(data), IeNoteKind.StaleRpn);

        Assert.Equal((IeSampleCompany.CianId, new DateTime(2027, 1, 20, 9, 0, 0)), (stale.EmployeeId, stale.Date));
    }

    [Fact]
    public void AnRpnForAnotherTaxYearBlocksAndThePayIsWorkedOnEmergencyTax()
    {
        CompanyData data = IeSampleCompany.Company();
        IeSampleCompany.Employee(data, IeSampleCompany.CianId).Ie!.Rpn!.TaxYear = 2026;
        IePayrollService service = Service();

        PayRun run = service.CreateDraft(data, PayFrequency.Monthly, IeSampleCompany.January29)!;

        IeNote mismatch = Blocking(service.Notes, IeNoteKind.RpnTaxYearMismatch);
        Assert.Equal((2026m, "2027"), (mismatch.Amount, mismatch.Detail));
        Assert.Equal(IeTaxBasis.Emergency, run.Lines.Single(l => l.EmployeeId == IeSampleCompany.CianId).Ie!.Basis);
    }

    [Fact]
    public void AnEmployeeTwiceInTheRunBlocks()
    {
        CompanyData data = IeSampleCompany.Company();

        IReadOnlyList<IeNote> notes = MonthlyNotes(data, run => run.Lines.Add(IePayrollService.NewLine(IeSampleCompany.Employee(data, IeSampleCompany.CianId))));

        Assert.Equal(IeSampleCompany.CianId, Blocking(notes, IeNoteKind.RepeatedLine).EmployeeId);
    }

    [Fact]
    public void ANegativeNetPayBlocks()
    {
        CompanyData data = IeSampleCompany.Company();

        IReadOnlyList<IeNote> notes = MonthlyNotes(data, run => run.Lines.Single(l => l.EmployeeId == IeSampleCompany.CianId).Ie!.OtherPay
            .Add(new IeOtherPayItem { Kind = IeOtherPayKind.Loan, Amount = 4_000m }));

        Assert.Equal(1_076.20m, Blocking(notes, IeNoteKind.NegativeNetPay).Amount);
    }

    [Fact]
    public void PayJustOverTheEmployerStepSaysWhatItCosts()
    {
        CompanyData data = IeSampleCompany.Company();

        IeNote step = Assert.Single(WeeklyNotes(data, darraghHours: 39m), n => n.Kind == IeNoteKind.EmployerPrsiStep);

        Assert.Equal((IeSampleCompany.DarraghId, 4.50m), (step.EmployeeId, step.Amount));
        IePayrollRateTable rates = new IePayrollRateService(new UsCachePlatformService(_cache)).GetForDate(IeSampleCompany.January29)!;
        Assert.Equal((600m, 11.40m, 9.15m), IeEngineNotes.EmployerStep(rates, PayFrequency.Weekly, IeSampleCompany.January29));
    }

    [Fact]
    public void SomeoneUnderSixteenIsOnClassM()
    {
        CompanyData data = IeSampleCompany.Company();
        IeSampleCompany.Employee(data, IeSampleCompany.DarraghId).Ie!.DateOfBirth = new DateTime(2011, 6, 1);
        IePayrollService service = Service();
        PayRun run = service.CreateDraft(data, PayFrequency.Weekly, IeSampleCompany.January29)!;
        run.Lines.Single(l => l.EmployeeId == IeSampleCompany.DarraghId).Ie!.Hours = 10m;
        service.Recalculate(data, run);

        Assert.Single(service.Notes, n => n.Kind == IeNoteKind.UnderSixteenClassM && n.EmployeeId == IeSampleCompany.DarraghId);
        IePayLine darragh = run.Lines.Single(l => l.EmployeeId == IeSampleCompany.DarraghId).Ie!;
        Assert.Equal((IePrsiClass.M, 0m, 0m, 0m), (darragh.Prsi.Class, darragh.Prsi.Employee, darragh.Prsi.Employer, darragh.PayForPrsi));
    }

    [Fact]
    public void ANewEnrolmentAsksForTheLetterAndStartsTheContributions()
    {
        CompanyData data = IeSampleCompany.Company();
        Employee niamh = IeSampleCompany.Employee(data, IeSampleCompany.NiamhId);
        niamh.Ie!.Aepn = new IeAepnEntry
        {
            AepnNumber = "AE1000008",
            Ppsn = niamh.Ie.Ppsn,
            EmploymentId = niamh.Ie.EmploymentId,
            EnrolmentDate = new DateTime(2027, 1, 25),
            Status = "ENROLLED",
            EmployeeRate = 1.5m,
            EmployerRate = 1.5m,
            DownloadedAt = IeSampleCompany.AepnDownloaded,
        };
        IePayrollService service = Service();

        PayRun run = service.CreateDraft(data, PayFrequency.Monthly, IeSampleCompany.January29)!;

        IeNote enrolled = Assert.Single(service.Notes, n => n.Kind == IeNoteKind.NewEnrolment);
        Assert.Equal((IeSampleCompany.NiamhId, new DateTime(2027, 1, 25)), (enrolled.EmployeeId, enrolled.Date));
        Assert.Equal(32.14m, run.Lines.Single(l => l.EmployeeId == IeSampleCompany.NiamhId).Ie!.MyFutureFund!.Employee);
        Assert.Equal(64.28m, Assert.Single(service.Notes, n => n.Kind == IeNoteKind.MyFutureFundDeadline).Amount);
    }

    [Fact]
    public void AnAepnOlderThanThePayDateIsWorthKnowing()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();

        service.CreateDraft(data, PayFrequency.Weekly, new DateTime(2027, 2, 5));

        IeNote stale = Assert.Single(service.Notes, n => n.Kind == IeNoteKind.StaleAepn);
        Assert.Equal((false, IeSampleCompany.AepnDownloaded), (stale.Blocks, stale.Date));
    }

    [Fact]
    public void RevenuesDataQualityChecksBlockALineThatBreaksThem()
    {
        Employee employee = IePayStaff.Siobhan();
        employee.Ie!.Ppsn = "0000003F";
        employee.Ie.EmploymentId = "4";
        var line = new IePayLine
        {
            Frequency = PayFrequency.Weekly,
            TaxYear = 2027,
            Basis = IeTaxBasis.Emergency,
            GrossPay = 100m,
            PayForIncomeTax = 120m,
            PayForUsc = 110m,
            Rpn = new IeRpn { TaxYear = 2027, UscStatus = IeUscStatus.Exempt },
            Usc = new IeUscWorking { Usc = 5m },
        };
        var prsi = new IePrsiResult(new IePrsiWorking(), 0m, false, false, new IePrsiRatePeriod());

        List<IeNote> notes = IeEngineNotes.ForLine(employee, line, line.Rpn, prsi, 0m, false, null, null, IePayStaff.Week5Start, IePayStaff.PayDate, IeTestRates.Edition2027());

        Assert.Equal(
            new[] { IeNoteKind.GrossBelowPayForIncomeTax, IeNoteKind.GrossBelowPayForUsc, IeNoteKind.UscPayBelowTaxPay, IeNoteKind.EmergencyWithNoTax, IeNoteKind.UscOnExemptEmployee },
            notes.Where(n => n.Blocks).Select(n => n.Kind));
    }

    [Fact]
    public void EveryNoteKindHasASentence()
    {
        foreach (IeNoteKind kind in Enum.GetValues<IeNoteKind>())
        {
            Assert.False(string.IsNullOrEmpty(IeEngineNotes.Sentence(new IeNote(kind, "EMP", Blocks: false), PayFrequency.Weekly)), kind.ToString());
        }
    }
}
