using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// Corrib Bakehouse's January 2027 runs through the real service, engine and built-in edition, checked against every figure in design 3.2 to 3.4.
public class IeSampleCompanyTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-sample-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IePayrollService Service() => new(rates: new IePayrollRateService(new UsCachePlatformService(_cache)));

    private static IePayLine Ie(PayRun run, string employeeId) => run.Lines.Single(l => l.EmployeeId == employeeId).Ie!;

    private static decimal Employee(IePayLine line, string code) => line.Statutory.Where(s => s.Code == code).Sum(s => s.Employee);

    private static decimal Employer(IePayLine line, string code) => line.Statutory.Where(s => s.Code == code).Sum(s => s.Employer);

    private static decimal ToRevenue(IEnumerable<PayRun> runs, string? code = null) =>
        runs.SelectMany(r => r.Lines).SelectMany(l => l.Ie!.Statutory).Where(s => s.AgencyId == IeAgencies.Revenue && (code == null || s.Code == code)).Sum(s => s.Employee + s.Employer);

    private static void AssertLine(IePayLine line, decimal gross, decimal tax, decimal usc, decimal prsiEmployee, decimal prsiEmployer, decimal net)
    {
        Assert.Equal(gross, line.GrossPay);
        Assert.Equal(tax, line.Tax.Tax);
        Assert.Equal(usc, line.Usc.Usc);
        Assert.Equal(prsiEmployee, line.Prsi.Employee);
        Assert.Equal(prsiEmployer, line.Prsi.Employer);
        Assert.Equal(net, line.NetPay);
        Assert.Equal(tax, Employee(line, IeStatutoryCodes.IncomeTax));
        Assert.Equal(usc, Employee(line, IeStatutoryCodes.Usc));
        Assert.Equal((prsiEmployee, prsiEmployer), (Employee(line, IeStatutoryCodes.Prsi), Employer(line, IeStatutoryCodes.Prsi)));
    }

    [Fact]
    public void WeeksOneToFourEachPayTheDesignsFigures()
    {
        CompanyData data = IeSampleCompany.Company();
        List<PayRun> weeks = IeSampleCompany.RunWeeks(Service(), data, 4);

        for (var week = 1; week <= 4; week++)
        {
            PayRun run = weeks[week - 1];
            bool odd = week % 2 == 1;
            AssertLine(Ie(run, IeSampleCompany.SiobhanId), 650m, 48.26m, 10.21m, 28.28m, 74.10m, 553.50m);
            AssertLine(Ie(run, IeSampleCompany.DarraghId), 372m, 0m, 3.98m, 7.51m, 34.04m, 360.51m);
            AssertLine(Ie(run, IeSampleCompany.TomasId), 560m, 30.26m, odd ? 7.74m : 7.73m, 24.36m, 51.24m, odd ? 489.24m : 489.25m);
            Assert.Equal((9.75m, 9.75m), (Ie(run, IeSampleCompany.SiobhanId).MyFutureFund!.Employee, Ie(run, IeSampleCompany.SiobhanId).MyFutureFund!.Employer));
            Assert.Equal((8.40m, 8.40m), (Ie(run, IeSampleCompany.TomasId).MyFutureFund!.Employee, Ie(run, IeSampleCompany.TomasId).MyFutureFund!.Employer));
            Assert.Null(Ie(run, IeSampleCompany.DarraghId).MyFutureFund);

            Assert.Equal(1_582m, run.TotalGross);
            Assert.Equal(78.52m, run.Lines.Sum(l => l.Ie!.Tax.Tax));
            Assert.Equal(odd ? 21.93m : 21.92m, run.Lines.Sum(l => l.Ie!.Usc.Usc));
            Assert.Equal((60.15m, 159.38m), (run.Lines.Sum(l => l.Ie!.Prsi.Employee), run.Lines.Sum(l => l.Ie!.Prsi.Employer)));
            Assert.Equal(odd ? 1_403.25m : 1_403.26m, run.TotalNetPay);
            Assert.Equal(week, Ie(run, IeSampleCompany.SiobhanId).PeriodNumber);
        }
    }

    [Fact]
    public void WeekOneIsReportedOnTheBankHolidayForTheWeekEndingThatFriday()
    {
        CompanyData data = IeSampleCompany.Company();
        PayRun week1 = IeSampleCompany.RunWeeks(Service(), data, 1)[0];

        Assert.Equal(new DateTime(2027, 1, 1), week1.PayDate);
        Assert.Equal((new DateTime(2026, 12, 26), new DateTime(2027, 1, 1)), (week1.PeriodStart, week1.PeriodEnd));
        IePayLine siobhan = Ie(week1, IeSampleCompany.SiobhanId);
        Assert.Equal((2027, 1, 1, 53), (siobhan.TaxYear, siobhan.WeekNumber, siobhan.PeriodNumber, siobhan.PeriodsInYear));
    }

    [Fact]
    public void WeekFiveMatchesDesignSectionThreeTwo()
    {
        CompanyData data = IeSampleCompany.Company();
        PayRun week5 = IeSampleCompany.RunWeeks(Service(), data)[4];

        IePayLine siobhan = Ie(week5, IeSampleCompany.SiobhanId);
        AssertLine(siobhan, 650m, 48.26m, 10.21m, 28.28m, 74.10m, 553.50m);
        Assert.Equal(("A1", 1), (siobhan.Prsi.Weeks.Single().Subclass, siobhan.Prsi.Weeks.Single().Weeks));
        Assert.Equal((3_250m, 650m, 408.70m, 4_471.20m, 193.04m), (siobhan.Tax.PayToDate, siobhan.Tax.TaxToDateBeforeCredits, siobhan.Tax.CumulativeCredits, siobhan.Tax.CumulativeCutOff, siobhan.Tax.TaxAlreadyDeducted));
        Assert.Equal((3_250m, 51.05m, 40.84m), (siobhan.Usc.PayToDate, siobhan.Usc.UscToDate, siobhan.Usc.AlreadyDeducted));
        Assert.Equal((81.74m, 894.24m), (siobhan.Tax.PeriodCredits, siobhan.Tax.PeriodCutOff));

        IePayLine darragh = Ie(week5, IeSampleCompany.DarraghId);
        AssertLine(darragh, 372m, 0m, 3.98m, 7.51m, 34.04m, 360.51m);
        Assert.Equal(IeTaxBasis.Week1, darragh.Basis);
        Assert.Equal(("AX", 8.67m), (darragh.Prsi.Weeks.Single().Subclass, darragh.Prsi.Weeks.Single().Credit));

        IePayLine tomas = Ie(week5, IeSampleCompany.TomasId);
        AssertLine(tomas, 896m, 97.46m, 16.69m, 24.36m, 81.98m, 744.05m);
        Assert.True(tomas.IsFinal);
        Assert.Equal(336m, tomas.Items.Single(i => i.Kind == IePayItemKind.UntakenLeave).Amount);
        Assert.Equal(new[] { ("AL", 1, 51.24m), ("A0", 1, 30.74m) }, tomas.Prsi.Weeks.Select(w => (w.Subclass, w.Weeks, w.Employer)));
        Assert.Equal((3_136m, 218.50m + 408.70m, 121.04m), (tomas.Tax.PayToDate, tomas.Tax.TaxToDateBeforeCredits, tomas.Tax.TaxAlreadyDeducted));
        Assert.Equal((47.63m, 30.94m), (tomas.Usc.UscToDate, tomas.Usc.AlreadyDeducted));
        Assert.Equal((13.44m, 13.44m, new DateTime(2027, 1, 29)), (tomas.MyFutureFund!.Employee, tomas.MyFutureFund.Employer, tomas.MyFutureFund.ExitDate));

        Assert.Equal(1_918m, week5.TotalGross);
        Assert.Equal(145.72m, week5.Lines.Sum(l => l.Ie!.Tax.Tax));
        Assert.Equal(30.88m, week5.Lines.Sum(l => l.Ie!.Usc.Usc));
        Assert.Equal((60.15m, 190.12m), (week5.Lines.Sum(l => l.Ie!.Prsi.Employee), week5.Lines.Sum(l => l.Ie!.Prsi.Employer)));
        Assert.Equal((23.19m, 23.19m), (week5.Lines.Sum(l => l.Ie!.MyFutureFund?.Employee ?? 0m), week5.Lines.Sum(l => l.Ie!.MyFutureFund?.Employer ?? 0m)));
        Assert.Equal(1_658.06m, week5.TotalNetPay);
    }

    [Fact]
    public void JanuaryMatchesDesignSectionThreeThree()
    {
        CompanyData data = IeSampleCompany.Company();
        PayRun january = IeSampleCompany.January(Service(), data);

        IePayLine aoife = Ie(january, IeSampleCompany.AoifeId);
        AssertLine(aoife, 5_337.50m, 1_005.83m, 119.87m, 232.18m, 0m, 3_642.12m);
        Assert.Equal((5_000m, 337.50m), (aoife.CashPay, aoife.NotionalPay));
        Assert.Equal(("S1", 5), (aoife.Prsi.Weeks.Single().Subclass, aoife.Prsi.Weeks.Single().Weeks));
        Assert.Equal(IeBenefitKind.CompanyCar, aoife.Benefits.Single().Kind);

        IePayLine cian = Ie(january, IeSampleCompany.CianId);
        AssertLine(cian, 3_750m, 358.33m, 72.24m, 163.13m, 427.50m, 2_923.80m);
        Assert.Equal((3_562.50m, 3_750m), (cian.PayForIncomeTax, cian.PayForUsc));
        Assert.Equal((187.50m, 112.50m), (cian.Pensions.Single().Employee, cian.Pensions.Single().Employer));
        Assert.Equal(45m, cian.Lpt);
        Assert.Equal(45m, Employee(cian, IeStatutoryCodes.Lpt));
        Assert.Equal(("A1", 5), (cian.Prsi.Weeks.Single().Subclass, cian.Prsi.Weeks.Single().Weeks));
        Assert.Equal((354.17m, 3_875m), (cian.Tax.PeriodCredits, cian.Tax.PeriodCutOff));

        IePayLine niamh = Ie(january, IeSampleCompany.NiamhId);
        AssertLine(niamh, 2_142.86m, 428.57m, 171.43m, 93.21m, 196.07m, 1_449.65m);
        Assert.Equal((IeTaxBasis.Emergency, IeEmergencyReason.FirstJobNotRegistered), (niamh.Basis, niamh.EmergencyReason));
        Assert.Equal(3_875m, niamh.Tax.CumulativeCutOff);
        Assert.Equal(("AL", 4), (niamh.Prsi.Weeks.Single().Subclass, niamh.Prsi.Weeks.Single().Weeks));
        Assert.Equal(21m, niamh.WorkingDays);

        Assert.Equal(11_230.36m, january.TotalGross);
        Assert.Equal(187.50m, january.Lines.Sum(l => l.Ie!.Pensions.Sum(p => p.Employee)));
        Assert.Equal(1_792.73m, january.Lines.Sum(l => l.Ie!.Tax.Tax));
        Assert.Equal(363.54m, january.Lines.Sum(l => l.Ie!.Usc.Usc));
        Assert.Equal((488.52m, 623.57m), (january.Lines.Sum(l => l.Ie!.Prsi.Employee), january.Lines.Sum(l => l.Ie!.Prsi.Employer)));
        Assert.Equal(45m, january.Lines.Sum(l => l.Ie!.Lpt));
        Assert.Equal(8_015.57m, january.TotalNetPay);
    }

    [Fact]
    public void JanuaryCostsTheBusinessItsCashPayPlusItsShareAndOwesCiansProviderThreeHundred()
    {
        CompanyData data = IeSampleCompany.Company();
        PayRun january = IeSampleCompany.January(Service(), data);

        Assert.Equal(10_892.86m, january.TotalGross - january.TotalNotionalPay);
        Assert.Equal(11_628.93m, january.TotalCost);
        Assert.Equal(300m, january.Lines.SelectMany(l => l.Ie!.Statutory).Where(s => s.AgencyId == IeAgencies.Pension(IeSampleCompany.CianPrsaId)).Sum(s => s.Employee + s.Employer));
        Assert.Equal("Galway Bay PRSA", Ie(january, IeSampleCompany.CianId).Statutory.Single(s => s.Code == IeStatutoryCodes.Pension).AgencyName);
        Assert.Equal(new DateTime(2027, 2, 21), IePensions.DueBy(january.PayDate, new IePayrollRateService(new UsCachePlatformService(_cache)).GetForDate(january.PayDate)!.Deadlines));
    }

    [Fact]
    public void JanuaryOwesRevenueAndNaersaWhatDesignSectionThreeFourSays()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        List<PayRun> weeks = IeSampleCompany.RunWeeks(service, data);
        PayRun monthly = IeSampleCompany.January(service, data);

        Assert.Equal((459.80m, 1_792.73m), (ToRevenue(weeks, IeStatutoryCodes.IncomeTax), ToRevenue([monthly], IeStatutoryCodes.IncomeTax)));
        Assert.Equal((118.58m, 363.54m), (ToRevenue(weeks, IeStatutoryCodes.Usc), ToRevenue([monthly], IeStatutoryCodes.Usc)));
        Assert.Equal((1_128.39m, 1_112.09m), (ToRevenue(weeks, IeStatutoryCodes.Prsi), ToRevenue([monthly], IeStatutoryCodes.Prsi)));
        Assert.Equal((0m, 45m), (ToRevenue(weeks, IeStatutoryCodes.Lpt), ToRevenue([monthly], IeStatutoryCodes.Lpt)));
        Assert.Equal((1_706.77m, 3_313.36m), (ToRevenue(weeks), ToRevenue([monthly])));
        Assert.Equal(5_020.13m, ToRevenue([.. weeks, monthly]));
        Assert.Equal(3_313.36m, monthly.Lines.Sum(l => l.IeRemittance) - 300m);

        PayRun week5 = weeks[4];
        Assert.Equal(46.38m, week5.Lines.SelectMany(l => l.Ie!.Statutory).Where(s => s.AgencyId == IeAgencies.Naersa).Sum(s => s.Employee + s.Employer));
        Assert.DoesNotContain(monthly.Lines.SelectMany(l => l.Ie!.Statutory), s => s.AgencyId == IeAgencies.Naersa);

        List<PayRunLine> siobhan = IePayrollService.EarlierThisYear(data, IeSampleCompany.SiobhanId, new PayRun { Id = "next", PayDate = new DateTime(2027, 2, 5) });
        List<PayRunLine> tomas = IePayrollService.EarlierThisYear(data, IeSampleCompany.TomasId, new PayRun { Id = "next", PayDate = new DateTime(2027, 2, 5) });
        Assert.Equal(3_250m, IeMyFutureFund.GrossEarlierThisYear(siobhan.Select(l => l.Ie!), null));
        Assert.Equal(3_136m, IeMyFutureFund.GrossEarlierThisYear(tomas.Select(l => l.Ie!), null));
    }

    [Fact]
    public void ThePayRunsPageTotalsSixRunsThisYear()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        IeSampleCompany.RunWeeks(service, data);
        IeSampleCompany.January(service, data);

        List<PayRun> standing = [.. data.PayRuns.Where(IePayrollService.Stands)];
        Assert.Equal(6, standing.Count);
        Assert.Equal(19_476.36m, standing.Sum(r => r.TotalGross));
        Assert.Equal(15_286.65m, standing.Sum(r => r.TotalNetPay));
    }

    [Fact]
    public void JanuarysReviewSaysWhatScreenIe8Shows()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        service.CreateDraft(data, PayFrequency.Monthly, IeSampleCompany.January29);

        Assert.DoesNotContain(service.Notes, n => n.Blocks);
        Assert.Equal(
            new[]
            {
                (IeNoteKind.ClassSDirector, IeSampleCompany.AoifeId),
                (IeNoteKind.CompanyCarNotionalPay, IeSampleCompany.AoifeId),
                (IeNoteKind.EmergencyTax, IeSampleCompany.NiamhId),
                (IeNoteKind.NewLpt, IeSampleCompany.CianId),
                (IeNoteKind.SendByPayDate, string.Empty),
            },
            service.Notes.Select(n => (n.Kind, n.EmployeeId)).OrderBy(n => n.Kind.ToString(), StringComparer.Ordinal));

        IeNote emergency = service.Notes.Single(n => n.Kind == IeNoteKind.EmergencyTax);
        IeNote classS = service.Notes.Single(n => n.Kind == IeNoteKind.ClassSDirector);
        IeNote lpt = service.Notes.Single(n => n.Kind == IeNoteKind.NewLpt);
        Assert.Equal((3_875m, 4.35m, 45m), (emergency.Amount, classS.Amount, lpt.Amount));
        Assert.Equal(IeSampleCompany.January29, service.Notes.Single(n => n.Kind == IeNoteKind.SendByPayDate).Date);

        IePayrollRateTable rates = new IePayrollRateService(new UsCachePlatformService(_cache)).GetForDate(IeSampleCompany.January29)!;
        var culture = System.Globalization.CultureInfo.GetCultureInfo("en-IE");
        Assert.Equal("Niamh Kelly has no RPN, so this pay is on emergency tax: 20% on the first €3,875.00 and 40% after, no tax credits, and USC at 8%. A cumulative RPN refunds the difference in the pay after it arrives.",
            string.Format(culture, IeEngineNotes.Sentence(emergency, PayFrequency.Monthly), IeEngineNotes.Arguments(emergency, "Niamh Kelly", rates, PayFrequency.Monthly, IeSampleCompany.January29, culture)));
        Assert.Equal("Aoife Brennan is a proprietary director on PRSI Class S: 4.35% from their pay and nothing from you.",
            string.Format(culture, IeEngineNotes.Sentence(classS, PayFrequency.Monthly), IeEngineNotes.Arguments(classS, "Aoife Brennan", rates, PayFrequency.Monthly, IeSampleCompany.January29, culture)));
    }

    [Fact]
    public void WeekFivesReviewAsksForTheMyFutureFundUploadBy1830()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        IeSampleCompany.RunWeeks(service, data, 4);
        IeSampleCompany.Weekly(service, data, IeSampleCompany.January29);

        Assert.DoesNotContain(service.Notes, n => n.Blocks);
        IeNote mff = service.Notes.Single(n => n.Kind == IeNoteKind.MyFutureFundDeadline);
        Assert.Equal((46.38m, new DateTime(2027, 1, 29, 18, 30, 0)), (mff.Amount, mff.Date));
        Assert.Equal(IeEngineNotes.MyFutureFundTodaySentence, IeEngineNotes.Sentence(mff, PayFrequency.Weekly, IeSampleCompany.January29));
        Assert.DoesNotContain(service.Notes, n => n.Kind is IeNoteKind.NewEnrolment or IeNoteKind.EmployerPrsiStep or IeNoteKind.StaleAepn or IeNoteKind.StaleRpn);
    }

    [Fact]
    public void ApprovalGivesEachRunRevenuesReferencesAndStampsTheRpnUsed()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        PayRun week5 = IeSampleCompany.RunWeeks(service, data)[4];
        PayRun january = IeSampleCompany.January(service, data);

        IePayLine siobhan = Ie(week5, IeSampleCompany.SiobhanId);
        Assert.Equal(("WEEKLY-2027-W05", 1, 1, "WEEKLY-2027-W05-4-1"), (siobhan.PayrollRunReference, siobhan.RunSequence, siobhan.SubmissionCount, siobhan.LineItemId));
        Assert.Equal(("2", IeSampleCompany.RpnImported), (siobhan.Rpn!.RpnNumber, siobhan.Rpn.ImportedAt));
        Assert.Equal(("AE1000003", IeSampleCompany.AepnDownloaded), (siobhan.MyFutureFund!.AepnNumber, siobhan.MyFutureFund.AepnDownloadedAt));
        Assert.Equal("MONTHLY-2027-M01-8-1", Ie(january, IeSampleCompany.NiamhId).LineItemId);
        Assert.Null(Ie(january, IeSampleCompany.NiamhId).Rpn);

        // A later import never changes an approved line.
        IeSampleCompany.Employee(data, IeSampleCompany.SiobhanId).Ie!.Rpn!.RpnNumber = "9";
        Assert.Equal("2", Ie(week5, IeSampleCompany.SiobhanId).Rpn!.RpnNumber);
    }

    [Fact]
    public void TomasFinalPayInTheWeekFiveRunEndsHisEmployment()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        IeSampleCompany.RunWeeks(service, data);

        Employee tomas = IeSampleCompany.Employee(data, IeSampleCompany.TomasId);
        Assert.Equal((new DateTime(2027, 1, 29), true), (tomas.EndDate, tomas.IsArchived));

        PayRun week6 = service.CreateDraft(data, PayFrequency.Weekly, new DateTime(2027, 2, 5))!;
        Assert.DoesNotContain(week6.Lines, l => l.EmployeeId == IeSampleCompany.TomasId);
        Assert.Equal(2, week6.Lines.Count);
    }

    [Fact]
    public void TomasFinalRunOnItsOwnPaysTheSameAsInTheWeeklyRun()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        IeSampleCompany.RunWeeks(service, data, 4);
        Employee tomas = IeSampleCompany.Employee(data, IeSampleCompany.TomasId);

        PayRun final = IeSampleCompany.Approve(service, data, service.CreateFinalRun(data, tomas, IeSampleCompany.January29)!);

        IePayLine line = Assert.Single(final.Lines).Ie!;
        Assert.Equal((true, 3m), (line.IsFinal, line.UntakenLeaveDays));
        AssertLine(line, 896m, 97.46m, 16.69m, 24.36m, 81.98m, 744.05m);
        Assert.True(tomas.IsArchived);

        PayRun week5 = IeSampleCompany.Weekly(service, data, IeSampleCompany.January29);
        Assert.DoesNotContain(week5.Lines, l => l.EmployeeId == IeSampleCompany.TomasId);
    }

    [Fact]
    public void NiamhsRpnRefundsHerEmergencyTaxInFebruary()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        IeSampleCompany.January(service, data);
        var imported = new DateTime(2027, 2, 26, 8, 0, 0);
        Employee niamh = IeSampleCompany.Employee(data, IeSampleCompany.NiamhId);
        niamh.Ie!.Rpn = IeSampleCompany.Rpn("1", niamh.Ie.Ppsn, niamh.Ie.EmploymentId, importedAt: imported);
        data.IePayrollFilings!.RpnImports.Add(new IeRpnImport { ImportedAt = imported, TaxYear = 2027, Rpns = 1, Matched = 1 });

        PayRun february = service.CreateDraft(data, PayFrequency.Monthly, new DateTime(2027, 2, 26), [IeSampleCompany.NiamhId])!;

        IePayLine line = Ie(february, IeSampleCompany.NiamhId);
        AssertLine(line, 3_000m, -108.34m, -97.67m, 130.50m, 342.00m, 3_075.51m);
        Assert.Equal((IeTaxBasis.Cumulative, (IeEmergencyReason?)null), (line.Basis, line.EmergencyReason));
        Assert.Equal(("A1", 4), (line.Prsi.Weeks.Single().Subclass, line.Prsi.Weeks.Single().Weeks));
        Assert.Equal(206.01m, service.Notes.Single(n => n.Kind == IeNoteKind.TaxRefund).Amount);
        Assert.DoesNotContain(service.Notes, n => n.Blocks);
    }

    [Fact]
    public void ASecondRunInWeekFivePaysSiobhansBonusOnTopOfHerWeek()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        IeSampleCompany.RunWeeks(service, data);
        Assert.True(IePayrollService.IsSecondRun(data, PayFrequency.Weekly, IeSampleCompany.January29));

        PayRun bonus = service.CreateSecondRun(data, PayFrequency.Weekly, IeSampleCompany.January29, [IeSampleCompany.SiobhanId])!;
        IePayLine entered = Ie(bonus, IeSampleCompany.SiobhanId);
        Assert.Equal(0m, entered.DaysPaid);
        entered.OtherPay.Add(new IeOtherPayItem { Kind = IeOtherPayKind.Bonus, Amount = 500m });
        service.Recalculate(data, bonus);
        IeSampleCompany.Approve(service, data, bonus);

        IePayLine line = Ie(bonus, IeSampleCompany.SiobhanId);
        AssertLine(line, 500m, 100m, 15m, 21.75m, 57m, 355.75m);
        Assert.Equal((7.50m, 7.50m), (line.MyFutureFund!.Employee, line.MyFutureFund.Employer));
        Assert.Equal(("A1", 0, 500m), (line.Prsi.Weeks.Single().Subclass, line.Prsi.Weeks.Single().Weeks, line.Prsi.Weeks.Single().Pay));
        Assert.Equal(("WEEKLY-2027-W05-R2", 2, "WEEKLY-2027-W05-R2-4-1"), (line.PayrollRunReference, line.RunSequence, line.LineItemId));
    }

    [Fact]
    public void VoidingWeekFiveTakesItOutOfTheYearAndTheRedoIsTheNextSequence()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        PayRun week5 = IeSampleCompany.RunWeeks(service, data)[4];
        foreach (Employee employee in data.Employees.Where(e => e.Id == IeSampleCompany.TomasId))
        {
            employee.IsArchived = false;
            employee.EndDate = null;
        }

        PayRun reversal = service.Void(data, week5)!;

        Assert.Equal(PayRunStatus.Void, week5.Status);
        Assert.False(IePayrollService.Stands(reversal));
        Assert.Equal(-1_918m, reversal.Lines.Sum(l => l.Ie!.GrossPay));
        Assert.Equal(-ToRevenue([week5]), ToRevenue([reversal]));
        Assert.Equal(-145.72m, reversal.Lines.Sum(l => l.Ie!.Tax.Tax));
        Assert.False(IePayrollService.IsSecondRun(data, PayFrequency.Weekly, IeSampleCompany.January29));

        PayRun redo = IeSampleCompany.Approve(service, data, IeSampleCompany.Weekly(service, data, IeSampleCompany.January29));
        Assert.Equal(1_658.06m, redo.TotalNetPay);
        Assert.Equal(48.26m, Ie(redo, IeSampleCompany.SiobhanId).Tax.Tax);
        Assert.Equal("WEEKLY-2027-W05-R2", Ie(redo, IeSampleCompany.SiobhanId).PayrollRunReference);
    }
}
