using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The pay engine on the sample company: the December 2026 monthly run, Lerato's weekly pay, Ayesha's final pay, mileage and late tables.</summary>
public class ZaPayrollEngineTests
{
    private static readonly DateTime DecemberStart = new(2026, 12, 1);
    private static readonly DateTime DecemberEnd = new(2026, 12, 31);
    private static readonly DateTime ChristmasEve = new(2026, 12, 24);

    private static readonly ZaPayrollEngine Engine = new();

    private static ZaPayrollRateTable Edition(DateTime date) =>
        ZaPayrollRateService.Shared.GetForDate(date) ?? throw new Xunit.Sdk.XunitException($"No edition covers {date:yyyy-MM-dd}.");

    private static (CompanyData Data, Employee Employee) Staff(string firstNames)
    {
        CompanyData data = ZaSampleStaff.Company();
        return (data, data.Employees.Single(e => e.Za!.FirstNames == firstNames));
    }

    private static ZaPayResult December(string firstNames, ZaPayEntries? entries = null, IReadOnlyList<PayRunLine>? earlier = null)
    {
        (CompanyData data, Employee employee) = Staff(firstNames);
        return Engine.Calculate(new ZaPayInput(
            employee, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, DecemberStart, DecemberEnd, ChristmasEve, entries ?? new ZaPayEntries(),
            earlier ?? [], [], 0m, 0m, false, Edition(ChristmasEve), []));
    }

    private static ZaPayResult AyeshaDecember() =>
        December("Ayesha", new ZaPayEntries { LeaveDays = 2m, OneOffs = [new ZaOneOff { Kind = ZaOneOffKind.Bonus, Amount = 22_000m }] });

    private static ZaPayResult ThaboDecember() => December("Thabo", new ZaPayEntries { OvertimeHours = 6m });

    /// <summary>Pieter's nine pays from March to November, each repaying R1,000 of his R27,000 loan, which leaves R18,000 at the start of December.</summary>
    private static ZaPayResult PieterDecember()
    {
        List<PayRunLine> earlier = Enumerable.Range(0, 9).Select(_ => new PayRunLine
        {
            EmployeeId = "EMP-002",
            Za = new ZaPayLine { Recoveries = [new ZaRecovery { Code = ZaRecovery.LoanCode, LoanId = "LOAN-001", Name = "Staff loan repayment", Amount = 1_000m }] },
        }).ToList();
        return December("Pieter", earlier: earlier);
    }

    private static decimal Item(ZaPayLine line, ZaPayItemKind kind) => line.Items.Where(i => i.Kind == kind).Sum(i => i.Amount);

    private static PayrollStatutoryLine Statutory(ZaPayLine line, string code) => line.Statutory.Single(s => s.Code == code);

    private static decimal Credits(ZaPayLine line) => line.Tax.MedicalCreditUsed + line.Tax.AdditionalMedicalCreditUsed;

    private static string Text(ZaPayNote note) => string.Format(CultureInfo.InvariantCulture, note.Format, [.. note.Args]);

    [Fact]
    public void NaledisDecemberLineMatchesTheDesign()
    {
        ZaPayResult result = December("Naledi");
        ZaPayLine line = result.Line;

        Assert.Equal(65_000.00m, Item(line, ZaPayItemKind.Salary));
        Assert.Equal(6_000.00m, Item(line, ZaPayItemKind.TravelAllowance));
        Assert.Equal(71_000.00m, result.GrossPay);
        Assert.Equal(4_875.00m, Item(line, ZaPayItemKind.PensionBenefit));
        Assert.Equal(3_450.00m, Item(line, ZaPayItemKind.MedicalBenefit));
        Assert.Equal(78_125.00m, line.Tax.Remuneration);
        Assert.Equal(9_750.00m, line.Tax.RetirementDeduction);
        Assert.Equal(18_002.33m, line.Tax.TaxBeforeCredits);
        Assert.Equal(1_006.00m, Credits(line));
        Assert.Equal(16_996.33m, line.Tax.Paye);
        Assert.Equal(177.12m, Statutory(line, ZaStatutoryCodes.Uif).Employee);
        Assert.Equal(177.12m, Statutory(line, ZaStatutoryCodes.Uif).Employer);
        Assert.Equal(683.75m, Statutory(line, ZaStatutoryCodes.Sdl).Employer);
        Assert.Equal(4_875.00m, Statutory(line, ZaStatutoryCodes.Pension).Employee);
        Assert.Equal(4_875.00m, Statutory(line, ZaStatutoryCodes.Pension).Employer);
        Assert.Equal(3_450.00m, Statutory(line, ZaStatutoryCodes.Medical).Employee);
        Assert.Equal(3_450.00m, Statutory(line, ZaStatutoryCodes.Medical).Employer);
        Assert.Equal(0.00m, line.TotalRecovered);
        Assert.Equal(45_501.55m, result.NetPay);
    }

    [Fact]
    public void NaledisStatutoryLinesComeInTheDesignsOrder()
    {
        ZaPayLine line = December("Naledi").Line;

        Assert.Equal(
            [
                (ZaStatutoryCodes.Paye, ZaStatutoryCodes.SarsAgency, 16_996.33m, 0.00m),
                (ZaStatutoryCodes.Uif, ZaStatutoryCodes.SarsAgency, 177.12m, 177.12m),
                (ZaStatutoryCodes.Sdl, ZaStatutoryCodes.SarsAgency, 0.00m, 683.75m),
                (ZaStatutoryCodes.Pension, "fund:pension", 4_875.00m, 4_875.00m),
                (ZaStatutoryCodes.Medical, "fund:medical", 3_450.00m, 3_450.00m),
            ],
            line.Statutory.Select(s => (s.Code, s.AgencyId, s.Employee, s.Employer)).ToList());
        Assert.Equal("Protea Umbrella Pension Fund", Statutory(line, ZaStatutoryCodes.Pension).AgencyName);
        Assert.Equal(9_185.87m, line.EmployerShare);
    }

    [Fact]
    public void PietersDecemberLineMatchesTheDesign()
    {
        ZaPayResult result = PieterDecember();
        ZaPayLine line = result.Line;

        Assert.Equal(28_000.00m, result.GrossPay);
        Assert.Equal(1_400.00m, Item(line, ZaPayItemKind.ProvidentBenefit));
        Assert.Equal(123.75m, Item(line, ZaPayItemKind.LoanBenefit));
        Assert.Equal(29_523.75m, line.Tax.Remuneration);
        Assert.Equal(2_800.00m, line.Tax.RetirementDeduction);
        Assert.Equal(3_015.43m, line.Tax.TaxBeforeCredits);
        Assert.Equal(752.00m, line.Tax.MedicalCreditUsed);
        Assert.Equal(281.05m, line.Tax.AdditionalMedicalCreditUsed);
        Assert.Equal(1_033.05m, Credits(line));
        Assert.Equal(1_982.38m, line.Tax.Paye);
        Assert.Equal(177.12m, Statutory(line, ZaStatutoryCodes.Uif).Employee);
        Assert.Equal(177.12m, Statutory(line, ZaStatutoryCodes.Uif).Employer);
        Assert.Equal(267.24m, Statutory(line, ZaStatutoryCodes.Sdl).Employer);
        Assert.Equal(1_400.00m, Statutory(line, ZaStatutoryCodes.Provident).Employee);
        Assert.Equal(1_400.00m, Statutory(line, ZaStatutoryCodes.Provident).Employer);
        Assert.Equal(3_100.00m, Statutory(line, ZaStatutoryCodes.Medical).Employee);
        Assert.Equal(0.00m, Statutory(line, ZaStatutoryCodes.Medical).Employer);
        ZaRecovery loan = Assert.Single(line.Recoveries);
        Assert.Equal((ZaRecovery.LoanCode, "LOAN-001", 1_000.00m), (loan.Code, loan.LoanId, loan.Amount));
        Assert.Equal(20_340.50m, result.NetPay);
    }

    [Fact]
    public void AyeshasDecemberLineMatchesTheDesign()
    {
        ZaPayResult result = AyeshaDecember();
        ZaPayLine line = result.Line;

        Assert.Equal(22_000.00m, Item(line, ZaPayItemKind.Salary));
        Assert.Equal(500.00m, Item(line, ZaPayItemKind.CellPhoneAllowance));
        Assert.Equal(22_000.00m, Item(line, ZaPayItemKind.Bonus));
        Assert.Equal(44_500.00m, result.GrossPay);
        Assert.Equal(44_500.00m, line.Tax.Remuneration);
        Assert.Equal(0.00m, line.Tax.RetirementDeduction);
        Assert.Equal(8_451.00m, line.Tax.TaxBeforeCredits);
        Assert.Equal(0.00m, Credits(line));
        Assert.Equal(8_451.00m, line.Tax.Paye);
        Assert.Equal(177.12m, Statutory(line, ZaStatutoryCodes.Uif).Employee);
        Assert.Equal(177.12m, Statutory(line, ZaStatutoryCodes.Uif).Employer);
        Assert.Equal(445.00m, Statutory(line, ZaStatutoryCodes.Sdl).Employer);
        Assert.Equal(35_871.88m, result.NetPay);
        Assert.Equal(2m, line.LeaveTaken);
    }

    [Fact]
    public void SiphosDecemberLineMatchesTheDesign()
    {
        ZaPayResult result = December("Sipho");
        ZaPayLine line = result.Line;

        Assert.Equal(5_400.00m, result.GrossPay);
        Assert.Equal(5_400.00m, line.Tax.Remuneration);
        Assert.Equal(0.00m, line.Tax.TaxBeforeCredits);
        Assert.Equal(0.00m, line.Tax.Paye);
        Assert.DoesNotContain(line.Statutory, s => s.Code == ZaStatutoryCodes.Paye);
        Assert.Equal(54.00m, Statutory(line, ZaStatutoryCodes.Uif).Employee);
        Assert.Equal(54.00m, Statutory(line, ZaStatutoryCodes.Uif).Employer);
        Assert.Equal(54.00m, Statutory(line, ZaStatutoryCodes.Sdl).Employer);
        Assert.Equal(5_346.00m, result.NetPay);
        Assert.Equal(173.33m, line.OrdinaryHours);
        Assert.False(line.BelowMinimumWage);
    }

    [Fact]
    public void ThabosDecemberLineMatchesTheDesign()
    {
        ZaPayResult result = ThaboDecember();
        ZaPayLine line = result.Line;

        ZaPayItem overtime = line.Items.Single(i => i.Kind == ZaPayItemKind.Overtime);
        Assert.Equal((ZaIrp5Codes.Overtime, 6m, 332.31m), (overtime.Code, overtime.Hours, overtime.Amount));
        Assert.Equal(7_532.31m, result.GrossPay);
        Assert.Equal(7_532.31m, line.Tax.Remuneration);
        Assert.Equal(0.00m, line.Tax.Paye);
        Assert.Equal(75.32m, Statutory(line, ZaStatutoryCodes.Uif).Employee);
        Assert.Equal(75.32m, Statutory(line, ZaStatutoryCodes.Uif).Employer);
        Assert.Equal(75.32m, Statutory(line, ZaStatutoryCodes.Sdl).Employer);
        Assert.Equal(7_456.99m, result.NetPay);
        Assert.Equal(195m, line.OrdinaryHours);
        Assert.Equal(6m, line.OvertimeHours);
    }

    [Fact]
    public void TheDecemberRunAddsUpToTheDesignsTotals()
    {
        ZaPayResult[] run = [December("Naledi"), PieterDecember(), AyeshaDecember(), December("Sipho"), ThaboDecember()];

        Assert.Equal(156_432.31m, run.Sum(r => r.GrossPay));
        Assert.Equal(27_429.71m, run.Sum(r => r.Line.Tax.Paye));
        Assert.Equal(660.68m, run.Sum(r => Statutory(r.Line, ZaStatutoryCodes.Uif).Employee));
        Assert.Equal(660.68m, run.Sum(r => Statutory(r.Line, ZaStatutoryCodes.Uif).Employer));
        Assert.Equal(1_525.31m, run.Sum(r => Statutory(r.Line, ZaStatutoryCodes.Sdl).Employer));
        Assert.Equal(6_275.00m, run.Sum(r => r.Line.Statutory.Where(s => s.Code is ZaStatutoryCodes.Pension or ZaStatutoryCodes.Provident).Sum(s => s.Employee)));
        Assert.Equal(6_550.00m, run.Sum(r => r.Line.Statutory.Where(s => s.Code == ZaStatutoryCodes.Medical).Sum(s => s.Employee)));
        Assert.Equal(9_725.00m, run.Sum(r => r.Line.Statutory.Where(s => s.AgencyId.StartsWith(ZaStatutoryCodes.FundAgencyPrefix)).Sum(s => s.Employer)));
        Assert.Equal(1_000.00m, run.Sum(r => r.Line.TotalRecovered));
        Assert.Equal(114_516.92m, run.Sum(r => r.NetPay));
    }

    [Fact]
    public void TheDecemberRunGivesTheDesignsWorthKnowingLines()
    {
        ZaPayResult[] run = [December("Naledi"), PieterDecember(), AyeshaDecember(), December("Sipho"), ThaboDecember()];
        List<ZaPayNote> notes = run.SelectMany(r => r.Notes).ToList();
        List<string> texts = notes.Select(Text).ToList();

        Assert.Contains("Ayesha Patel: her R22,000.00 bonus is taxed as a once-a-year payment, R5,720.00 of tax.", texts);
        Assert.Contains("Thabo Nkosi: 6 overtime hours at 1.5 times his normal rate, R332.31.", texts);
        Assert.Contains("Pieter van der Merwe: his interest-free loan of R18,000.00 is a taxable benefit of R123.75 at the 8.25% official rate.", texts);
        Assert.Equal("UIF stops at R177.12 each for 3 people paid over R17,712.", Text(ZaPayNotes.UifCeilingForRun(notes)!));
        Assert.DoesNotContain(notes, n => n.Format is ZaPayNotes.BelowNationalMinimum or ZaPayNotes.CarriedForward or ZaPayNotes.UnderUifHours);
    }

    [Fact]
    public void LeratosSundayWeekMatchesTheDesign()
    {
        (CompanyData data, Employee lerato) = Staff("Lerato");
        DateTime friday = new(2026, 12, 18);
        List<PayRunLine> earlierThisMonth =
        [
            new() { EmployeeId = lerato.Id, Za = new ZaPayLine { UifCapped = 1_280m } },
            new() { EmployeeId = lerato.Id, Za = new ZaPayLine { UifCapped = 1_280m } },
        ];

        ZaPayResult result = Engine.Calculate(new ZaPayInput(
            lerato, data.Settings.Company.ZaPayroll!, PayFrequency.Weekly, new DateTime(2026, 12, 12), friday, friday,
            new ZaPayEntries { OrdinaryHours = 40m, SundayHours = 5m }, earlierThisMonth, earlierThisMonth, 0m, 0m, false, Edition(friday), []));
        ZaPayLine line = result.Line;

        Assert.Equal(
            [(ZaIrp5Codes.Salary, ZaPayItemKind.Wages, 40m, 32.00m, 1_280.00m), (ZaIrp5Codes.Salary, ZaPayItemKind.Sunday, 5m, 64.00m, 320.00m)],
            line.Items.Select(i => (i.Code, i.Kind, i.Hours, i.Rate, i.Amount)).ToList());
        Assert.Equal(1_600.00m, result.GrossPay);
        Assert.Equal(0.00m, line.Tax.Paye);
        Assert.Equal(16.00m, Statutory(line, ZaStatutoryCodes.Uif).Employee);
        Assert.Equal(16.00m, Statutory(line, ZaStatutoryCodes.Uif).Employer);
        Assert.Equal(16.00m, Statutory(line, ZaStatutoryCodes.Sdl).Employer);
        Assert.Equal(1_584.00m, result.NetPay);
        Assert.Equal(40m, line.OrdinaryHours);
        Assert.Equal(5m, line.SundayHours);
        Assert.Equal(52, line.PeriodsInYear);
    }

    [Fact]
    public void AyeshasFinalPayMatchesTheDesign()
    {
        (CompanyData data, Employee ayesha) = Staff("Ayesha");
        DateTime lastDay = new(2027, 1, 29);
        ayesha.EndDate = lastDay;
        List<PayRunLine> earlier = Enumerable.Range(0, 9).Select(_ => TaxLine(ayesha, 22_500m, 22_500m, 0m, 2_731.00m))
            .Append(TaxLine(ayesha, 44_500m, 22_500m, 22_000m, 8_451.00m)).ToList();

        ZaPayResult result = Engine.Calculate(new ZaPayInput(
            ayesha, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), lastDay,
            new ZaPayEntries { LeavePayoutDays = 6.5m }, earlier, [], 0m, 0m, true, Edition(lastDay), []));
        ZaPayLine line = result.Line;

        Assert.Equal(22_000.00m, Item(line, ZaPayItemKind.Salary));
        Assert.Equal(500.00m, Item(line, ZaPayItemKind.CellPhoneAllowance));
        ZaPayItem leave = line.Items.Single(i => i.Kind == ZaPayItemKind.LeavePayout);
        Assert.Equal((ZaIrp5Codes.AnnualPayment, 6_600.00m), (leave.Code, leave.Amount));
        Assert.Equal(29_100.00m, result.GrossPay);
        Assert.Equal(4_447.00m, line.Tax.Paye);
        Assert.Equal(0.00m, line.Tax.Adjustment);
        Assert.True(line.Tax.FinalPeriod);
        Assert.Equal(177.12m, Statutory(line, ZaStatutoryCodes.Uif).Employee);
        Assert.Equal(291.00m, Statutory(line, ZaStatutoryCodes.Sdl).Employer);
        Assert.Equal(24_475.88m, result.NetPay);
        Assert.Equal(6.5m, line.LeavePaidOut);
        Assert.Equal(11, line.Period);
    }

    [Fact]
    public void NaledisFebruaryPayTakesTheYearsFinalFigure()
    {
        (CompanyData data, Employee naledi) = Staff("Naledi");
        DateTime payDate = new(2027, 2, 25);
        List<PayRunLine> earlier = Enumerable.Range(0, 11)
            .Select(_ => TaxLine(naledi, 78_125m, 68_375m, 0m, 16_996.33m, taxBeforeCredits: 18_002.33m, credit: 1_006m)).ToList();

        ZaPayResult result = Engine.Calculate(new ZaPayInput(
            naledi, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, new DateTime(2027, 2, 1), new DateTime(2027, 2, 28), payDate,
            new ZaPayEntries(), earlier, [], 0m, 0m, false, Edition(payDate), []));

        Assert.True(result.Line.Tax.FinalPeriod);
        Assert.Equal(16_996.37m, result.Line.Tax.Paye);
        Assert.Contains("Naledi Mokoena's PAYE is the year's final figure: R0.04 more to settle the tax year.", result.Notes.Select(Text));
    }

    [Fact]
    public void KilometrePayAboveSarssRateIsTaxedInFull()
    {
        (CompanyData data, Employee sipho) = Staff("Sipho");

        ZaPayResult result = Engine.Calculate(new ZaPayInput(
            sipho, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, DecemberStart, DecemberEnd, ChristmasEve,
            new ZaPayEntries(), [], [], 1_000m, 5_500m, false, Edition(ChristmasEve), []));
        ZaPayLine line = result.Line;

        ZaPayItem atRate = line.Items.Single(i => i.Kind == ZaPayItemKind.KilometrePay);
        Assert.Equal((ZaIrp5Codes.ReimbursiveTravel, 4_950.00m, 0.00m, false), (atRate.Code, atRate.Amount, atRate.Taxable, atRate.InGross));
        ZaPayItem above = line.Items.Single(i => i.Kind == ZaPayItemKind.KilometrePayTaxed);
        Assert.Equal((ZaIrp5Codes.ReimbursiveTravelTaxed, 550.00m, 550.00m, false), (above.Code, above.Amount, above.Taxable, above.InGross));
        Assert.Equal(5_400.00m, result.GrossPay);
        Assert.Equal(5_950.00m, line.Tax.Remuneration);
    }

    [Fact]
    public void NewTablesGiveBackMarchsOverDeductionOnTheAprilPay()
    {
        (CompanyData data, Employee naledi) = Staff("Naledi");
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll!;
        DateTime marchPay = new(2027, 3, 25);
        DateTime aprilPay = new(2027, 4, 23);
        ZaPayrollRateTable carriedForward = Edition(marchPay);
        Assert.True(carriedForward.CarriedForward);
        ZaPayrollRateTable real = ZaRateFile.Copy(carriedForward);
        real.Revision = 1;
        real.CarriedForward = false;
        real.IncomeTax.Rebates.Primary = 18_000m;

        ZaPayResult march = Engine.Calculate(new ZaPayInput(
            naledi, setup, PayFrequency.Monthly, new DateTime(2027, 3, 1), new DateTime(2027, 3, 31), marchPay,
            new ZaPayEntries(), [], [], 0m, 0m, false, carriedForward, []));
        PayRunLine marchLine = new() { EmployeeId = naledi.Id, GrossPay = march.GrossPay, Za = march.Line };

        ZaPayResult usual = Engine.Calculate(new ZaPayInput(
            naledi, setup, PayFrequency.Monthly, new DateTime(2027, 4, 1), new DateTime(2027, 4, 30), aprilPay,
            new ZaPayEntries(), [], [], 0m, 0m, false, real, []));
        ZaPayResult april = Engine.Calculate(new ZaPayInput(
            naledi, setup, PayFrequency.Monthly, new DateTime(2027, 4, 1), new DateTime(2027, 4, 30), aprilPay,
            new ZaPayEntries(), [marchLine], [], 0m, 0m, false, real, [carriedForward]));

        Assert.True(march.Line.Tax.EditionCarriedForward);
        Assert.Contains(
            "SARS's 2027/28 tables aren't in Argo Books yet, so this pay run uses the 2026/27 tables. Argo Books corrects the tax on a later pay once they arrive.",
            march.Notes.Select(Text));
        Assert.Equal(usual.Line.Tax.Paye - 15.00m, april.Line.Tax.Paye);
        Assert.Equal(-15.00m, april.Line.Tax.Adjustment);
        Assert.Equal(april.Line.Tax.Paye, Statutory(april.Line, ZaStatutoryCodes.Paye).Employee);
        Assert.Contains("Naledi Mokoena: the new tables mean R15.00 less tax so far this year, given back on this pay.", april.Notes.Select(Text));
        Assert.DoesNotContain(april.Notes, n => n.Format == ZaPayNotes.CarriedForward);
    }

    [Fact]
    public void PayTwiceAMonthIsRefused()
    {
        (CompanyData data, Employee naledi) = Staff("Naledi");
        naledi.PayFrequency = PayFrequency.SemiMonthly;

        var refused = Assert.Throws<ZaPayrollNotSupportedException>(() => Engine.Calculate(new ZaPayInput(
            naledi, data.Settings.Company.ZaPayroll!, PayFrequency.SemiMonthly, new DateTime(2026, 12, 16), DecemberEnd, DecemberEnd,
            new ZaPayEntries(), [], [], 0m, 0m, false, Edition(DecemberEnd), [])));

        Assert.Equal(ZaPayRefusals.TwiceMonthly, refused.Message);
    }

    [Fact]
    public void APayDateTheEditionDoesntCoverIsRefused()
    {
        (CompanyData data, Employee naledi) = Staff("Naledi");
        DateTime march = new(2027, 3, 25);

        var refused = Assert.Throws<ZaPayrollNotSupportedException>(() => Engine.Calculate(new ZaPayInput(
            naledi, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, new DateTime(2027, 3, 1), new DateTime(2027, 3, 31), march,
            new ZaPayEntries(), [], [], 0m, 0m, false, Edition(ChristmasEve), [])));

        Assert.Equal(ZaPayRefusals.NoRates, refused.Message);
    }

    [Fact]
    public void KilometrePayWithoutSarssRateIsRefusedWithItsOwnReason()
    {
        (CompanyData data, Employee sipho) = Staff("Sipho");
        ZaPayrollRateTable edition = ZaRateFile.Copy(Edition(ChristmasEve));
        edition.Allowances.KilometreRate = 0m;

        var refused = Assert.Throws<ZaPayrollNotSupportedException>(() => Engine.Calculate(new ZaPayInput(
            sipho, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, DecemberStart, DecemberEnd, ChristmasEve,
            new ZaPayEntries(), [], [], 1_000m, 5_500m, false, edition, [])));

        Assert.Equal(ZaPayRefusals.NoKilometreRate, refused.Message);
    }

    [Fact]
    public void ASalariedEmployeeGetsOnlyThePremiumForPublicHolidayHours()
    {
        ZaPayLine line = December("Thabo", new ZaPayEntries { HolidayHours = 8m }).Line;

        ZaPayItem holiday = line.Items.Single(i => i.Kind == ZaPayItemKind.PublicHoliday);
        Assert.Equal((ZaIrp5Codes.Salary, 8m, 295.39m), (holiday.Code, holiday.Hours, holiday.Amount));
    }

    [Fact]
    public void FewerThan24HoursAMonthPaysNoUif()
    {
        (CompanyData data, Employee sipho) = Staff("Sipho");
        sipho.StandardHoursPerWeek = 5m;

        ZaPayResult result = Engine.Calculate(new ZaPayInput(
            sipho, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, DecemberStart, DecemberEnd, ChristmasEve,
            new ZaPayEntries(), [], [], 0m, 0m, false, Edition(ChristmasEve), []));

        Assert.DoesNotContain(result.Line.Statutory, s => s.Code == ZaStatutoryCodes.Uif);
        Assert.Contains("Sipho Dlamini works fewer than 24 hours a month, so there's no UIF.", result.Notes.Select(Text));
    }

    [Fact]
    public void UsualHoursLeftUnsetStillPayUif()
    {
        (CompanyData data, Employee sipho) = Staff("Sipho");
        sipho.StandardHoursPerWeek = null;

        ZaPayResult result = Engine.Calculate(new ZaPayInput(
            sipho, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, DecemberStart, DecemberEnd, ChristmasEve,
            new ZaPayEntries(), [], [], 0m, 0m, false, Edition(ChristmasEve), []));

        Assert.Equal(54.00m, Statutory(result.Line, ZaStatutoryCodes.Uif).Employee);
    }

    [Fact]
    public void ASalariedJoinersHoursArePartOfAMonthSoEtiIsScaledDown()
    {
        (CompanyData data, Employee sipho) = Staff("Sipho");
        sipho.PayRate = 5_400m * 12;
        sipho.StandardHoursPerWeek = 45m;
        sipho.StartDate = new DateTime(2026, 6, 15);
        sipho.Za!.PayChanges.Clear();
        sipho.Za.Eti = sipho.Za.Eti with { EmployedFrom = null, MonthsBeforeArgo = 0 };
        sipho.Za.Minimum = new ZaWageMeasure { Kind = ZaWageMeasureKind.Own };
        DateTime june = new(2026, 6, 1), payDate = new(2026, 6, 25);

        ZaPayLine line = Engine.Calculate(new ZaPayInput(
            sipho, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, june, new DateTime(2026, 6, 30), payDate,
            new ZaPayEntries(), [], [], 0m, 0m, false, Edition(payDate), [])).Line;
        ZaEtiEmployeeMonth month = ZaEti.MonthFor(data, sipho, june, ZaPayrollRateService.Shared.GetForDate, [new PayRunLine { EmployeeId = sipho.Id, Za = line }]);

        Assert.Equal(2_880.00m, Item(line, ZaPayItemKind.Salary));
        Assert.Equal(104.00m, line.OrdinaryHours);
        Assert.Equal(975.00m, ZaEti.ForMonth(month, Edition(payDate).Eti, true).Amount);
    }

    /// <summary>Sipho on R30,000 a month from Tuesday 15 September 2026, halfway through the month.</summary>
    private static (CompanyData Data, Employee Sipho) SeptemberJoiner()
    {
        (CompanyData data, Employee sipho) = Staff("Sipho");
        sipho.PayRate = 30_000m * 12;
        sipho.StartDate = new DateTime(2026, 9, 15);
        sipho.Za!.PayChanges.Clear();
        return (data, sipho);
    }

    [Fact]
    public void AJoinersPartFirstMonthIsAnnualisedByItsShareOfTheMonth()
    {
        (CompanyData data, Employee sipho) = SeptemberJoiner();
        DateTime payDate = new(2026, 9, 25);

        ZaPayLine line = Engine.Calculate(new ZaPayInput(
            sipho, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, new DateTime(2026, 9, 1), new DateTime(2026, 9, 30), payDate,
            new ZaPayEntries(), [], [], 0m, 0m, false, Edition(payDate), [])).Line;

        // 16 of September's 30 days is 0.5333 of the month, so R16,000 is annualised as R16,000 / 0.5333 x 12 and its tax taken back to 0.5333 of a month's.
        Assert.Equal(16_000.00m, Item(line, ZaPayItemKind.Salary));
        Assert.Equal(0.5333m, line.Tax.PeriodPortion);
        Assert.Equal(360_022.50m, line.Tax.AnnualEquivalent);
        Assert.Equal(56_177.85m, line.Tax.AnnualTax);
        Assert.Equal(2_496.64m, line.Tax.Paye);
    }

    [Fact]
    public void AWholeMonthKeepsNoPeriodPortion()
    {
        Assert.Null(December("Naledi").Line.Tax.PeriodPortion);
    }

    [Fact]
    public void AJoinersYearEndCountsHerPartFirstMonthAsAShareOfAPeriod()
    {
        (CompanyData data, Employee sipho) = SeptemberJoiner();
        DateTime payDate = new(2027, 2, 25);
        List<PayRunLine> earlier = [TaxLine(sipho, 16_000m, 16_000m, 0m, 2_496.64m, portion: 0.5333m), .. Enumerable.Range(0, 4).Select(_ => TaxLine(sipho, 30_000m, 30_000m, 0m, 4_681.00m))];

        ZaPayResult result = Engine.Calculate(new ZaPayInput(
            sipho, data.Settings.Company.ZaPayroll!, PayFrequency.Monthly, new DateTime(2027, 2, 1), new DateTime(2027, 2, 28), payDate,
            new ZaPayEntries(), earlier, [], 0m, 0m, false, Edition(payDate), []));

        // 5.5333 months worked: R166,000 annualises to R360,002.17, whose tax x 5.5333 / 12 is R25,901.64, less R21,220.64 already taken.
        Assert.True(result.Line.Tax.FinalPeriod);
        Assert.Equal(360_002.17m, result.Line.Tax.AnnualEquivalent);
        Assert.Equal(4_681.00m, result.Line.Tax.Paye);
        Assert.Equal(0.00m, result.Line.Tax.Adjustment);
    }

    /// <summary>An earlier pay of the tax year by its tax working alone, as the final tax-period calculation reads it.</summary>
    private static PayRunLine TaxLine(
        Employee employee, decimal remuneration, decimal balance, decimal irregular, decimal paye, decimal? taxBeforeCredits = null, decimal credit = 0m,
        decimal? portion = null) => new()
    {
        EmployeeId = employee.Id,
        GrossPay = remuneration,
        Za = new ZaPayLine
        {
            Frequency = PayFrequency.Monthly,
            PeriodsInYear = 12,
            TaxYear = 2027,
            Tax = new ZaTaxWorking
            {
                Method = ZaTaxMethod.Tables,
                PeriodsInYear = 12,
                PeriodPortion = portion,
                Remuneration = remuneration,
                Irregular = irregular,
                Balance = balance,
                TaxBeforeCredits = taxBeforeCredits ?? paye,
                MedicalCredit = credit,
                MedicalCreditUsed = credit,
                Paye = paye,
                EditionRevision = 1,
            },
        },
    };
}
