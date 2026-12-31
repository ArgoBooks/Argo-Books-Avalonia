using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Za.ZaTestRuns;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The IRP5 and IT3(a) certificates built from Fynbos Bakery's recorded pay lines, their numbers and what they still need.</summary>
public class ZaCertificatesTests
{
    private const string Prefix = "72307678912027";

    private static ZaPayrollRateTable Edition() =>
        ZaPayrollRateService.Shared.GetForDate(new DateTime(2026, 12, 24)) ?? throw new Xunit.Sdk.XunitException("No edition covers 2026-12-24.");

    private static CompanyData Company(long nextCertificate = 1)
    {
        CompanyData data = ZaSampleStaff.Company();
        data.ZaPayrollFilings = new ZaPayrollFilingRecords { NextCertificate = nextCertificate };
        return data;
    }

    private static decimal? Income(ZaCertificate certificate, string code) => certificate.Income.SingleOrDefault(a => a.Code == code)?.Amount;

    private static decimal? Deduction(ZaCertificate certificate, string code) => certificate.Deductions.SingleOrDefault(a => a.Code == code)?.Amount;

    [Fact]
    public void TheNumberIsThePayeReferenceTheYearThePeriodAndAFourteenDigitCounter()
    {
        Assert.Equal("723076789120270200000000000007", ZaCertificates.Number("7230767891", 2027, "02", 7));
    }

    [Fact]
    public void TheNumberTakesOnlyThePayeReferencesDigits()
    {
        Assert.Equal("723076789120270200000000000007", ZaCertificates.Number(" 7230 767-891 ", 2027, "02", 7));
    }

    #region Ayesha's IRP5

    [Fact]
    public void AyeshasLeaverCertificateHasDesignSection35sFigures()
    {
        CompanyData data = Company(nextCertificate: 7);
        AyeshaToLeaving(data);

        ZaCertificate irp5 = ZaCertificates.ForLeaver(data, Find(data, "Ayesha"), Edition());

        Assert.Equal("723076789120270200000000000007", irp5.Number);
        Assert.Equal(ZaCertificateKind.Irp5, irp5.Kind);
        Assert.Equal("02", irp5.Period);
        Assert.Equal(2027, irp5.TaxYear);
        Assert.Equal(new DateTime(2026, 3, 1), irp5.From);
        Assert.Equal(new DateTime(2027, 1, 29), irp5.To);
        Assert.Equal(12.0000m, irp5.PeriodsInYear);
        Assert.Equal(11.0000m, irp5.PeriodsWorked);
        Assert.Equal(
            [new ZaCertificateAmount("3601", 242_000m), new ZaCertificateAmount("3605", 28_600m), new ZaCertificateAmount("3713", 5_500m)],
            irp5.Income);
        Assert.Equal(276_100m, irp5.GrossTaxable);
        Assert.Equal(0m, irp5.GrossNonTaxable);
        Assert.Empty(irp5.Deductions);
        Assert.Equal(37_477.00m, irp5.Paye);
        Assert.Equal(3_896.64m, irp5.Uif);
        Assert.Equal(2_761.00m, irp5.Sdl);
        Assert.Equal(44_134.64m, irp5.TotalTax);
        Assert.False(irp5.EtiIndicator);
        Assert.Empty(irp5.EtiMonths);
        Assert.Null(irp5.ReasonNoTax);
    }

    [Fact]
    public void AyeshasCertificateCarriesHerDetails()
    {
        CompanyData data = Company(nextCertificate: 7);
        AyeshaToLeaving(data);

        ZaCertificate irp5 = ZaCertificates.ForLeaver(data, Find(data, "Ayesha"), Edition());

        Assert.Equal("A", irp5.Nature);
        Assert.Equal("Patel", irp5.Surname);
        Assert.Equal("Ayesha", irp5.FirstNames);
        Assert.Equal("A", irp5.Initials);
        Assert.Equal("9509020449089", irp5.IdNumber);
        Assert.Equal(new DateTime(1995, 9, 2), irp5.DateOfBirth);
        Assert.Equal("1044567897", irp5.IncomeTaxNumber);
        Assert.Equal("003", irp5.EmployeeNumber);
        Assert.Equal("10710", irp5.Sic7Code);
        Assert.Equal("0214620188", irp5.WorkNumber);
        Assert.Equal("Rose Street", irp5.Residential.Street);
        Assert.Equal("14", irp5.WorkAddress.StreetNumber);
        Assert.Equal("Kloof Street", irp5.WorkAddress.Street);
        Assert.Equal("Gardens", irp5.WorkAddress.Suburb);
        Assert.Equal("Cape Town", irp5.WorkAddress.City);
        Assert.Equal("8001", irp5.WorkAddress.PostalCode);
        Assert.Equal("250655", irp5.BranchCode);
        Assert.Empty(ZaCertificates.Missing(irp5));
    }

    [Fact]
    public void TheAnnualReconciliationGivesALeaverTheSameCertificate()
    {
        CompanyData data = Company(nextCertificate: 7);
        AyeshaToLeaving(data);
        ZaCertificate leaving = ZaCertificates.ForLeaver(data, Find(data, "Ayesha"), Edition());
        ZaCertificates.Issue(data, [leaving], new DateTime(2027, 2, 5));

        ZaCertificate annual = ZaCertificates.Build(data, 2027, "02", Edition()).Single();

        Assert.Equal(leaving.Number, annual.Number);
        Assert.Equal(new DateTime(2027, 1, 29), annual.To);
        Assert.Equal(37_477.00m, annual.Paye);
    }

    #endregion

    #region Sipho's interim IT3(a)

    [Fact]
    public void SiphosInterimCertificateIsAnIt3aWithSixEtiMonths()
    {
        CompanyData data = Company();
        SiphoMonths(data, 6);

        ZaCertificate it3a = ZaCertificates.Build(data, 2027, "08", Edition()).Single();

        Assert.Equal(Prefix + "08" + "00000000000001", it3a.Number);
        Assert.Equal(ZaCertificateKind.It3a, it3a.Kind);
        Assert.Equal("08", it3a.Period);
        Assert.Equal(new DateTime(2026, 3, 1), it3a.From);
        Assert.Equal(new DateTime(2026, 8, 31), it3a.To);
        Assert.Equal([new ZaCertificateAmount("3601", 32_400m)], it3a.Income);
        Assert.Equal(32_400m, it3a.GrossTaxable);
        Assert.Equal(0.00m, it3a.Paye);
        Assert.Equal(648.00m, it3a.Uif);
        Assert.Equal(324.00m, it3a.Sdl);
        Assert.Equal(972.00m, it3a.TotalTax);
        Assert.Equal("02", it3a.ReasonNoTax);
        Assert.True(it3a.EtiIndicator);
        Assert.Equal(new DateTime(2026, 3, 1), it3a.EtiFrom);
        Assert.Equal(["03", "04", "05", "06", "07", "08"], it3a.EtiMonths.Select(m => m.Month));
        Assert.All(it3a.EtiMonths, m =>
        {
            Assert.Equal(1_500.00m, m.Eti);
            Assert.Equal(1, m.Cycle);
            Assert.Equal(160m, m.Hours);
            Assert.Equal(5_400.00m, m.Remuneration);
        });
        Assert.Equal(9_000.00m, it3a.EtiTotal);
    }

    [Fact]
    public void TheTaxableAllowancePartStaysWithinEightyPercentOfTheWholeRandAllowance()
    {
        CompanyData data = Company();
        Employee sipho = Find(data, "Sipho");
        foreach (DateTime payDay in MonthlyPayDays)
        {
            Add(data, payDay, Line(sipho, 12, 173.33m,
                [Item("3601", ZaPayItemKind.Salary, 5_400m), Item("3701", ZaPayItemKind.TravelAllowance, 2_500.18m, 2_000.14m)],
                [Uif(54.00m, 5_400m), Sdl(54.00m)], 5_400m));
        }

        ZaCertificate certificate = ZaCertificates.Build(data, 2027, "02", Edition()).Single();

        Assert.Equal(25_001m, Income(certificate, "3701"));
        Assert.Equal(20_000m, Deduction(certificate, "4582"));
    }

    [Fact]
    public void TheAnnualFileHasTwelveEtiMonthsWithTheUnpaidOnesAtCycleZero()
    {
        CompanyData data = Company();
        SiphoMonths(data, 6);

        ZaCertificate it3a = ZaCertificates.Build(data, 2027, "02", Edition()).Single();

        Assert.Equal(["03", "04", "05", "06", "07", "08", "09", "10", "11", "12", "01", "02"], it3a.EtiMonths.Select(m => m.Month));
        Assert.All(it3a.EtiMonths.Skip(6), m =>
        {
            Assert.Equal(0, m.Cycle);
            Assert.Equal(0.00m, m.Eti);
        });
        Assert.Equal(new DateTime(2027, 2, 28), it3a.To);
    }

    [Fact]
    public void ABusinessInAnIndustryThatCannotClaimLeavesTheEtiIndicatorOut()
    {
        CompanyData data = Company();
        data.Settings.Company.ZaPayroll!.Sic7Code = ZaSicCodes.NoEti.First();
        SiphoMonths(data, 6);

        ZaCertificate it3a = ZaCertificates.Build(data, 2027, "08", Edition()).Single();

        Assert.Null(it3a.EtiIndicator);
        Assert.Empty(it3a.EtiMonths);
    }

    #endregion

    #region Amounts by code

    [Fact]
    public void FundsAndMedicalAidGoInTheDeductionsWithTheEmployersShareDeemedPaidByTheEmployee()
    {
        CompanyData data = Company();
        December(data);

        ZaCertificate naledi = ZaCertificates.Build(data, 2027, "02", Edition()).Single(c => c.FirstNames == "Naledi");

        Assert.Equal(65_000m, Income(naledi, "3601"));
        Assert.Equal(6_000m, Income(naledi, "3701"));
        Assert.Equal(3_450m, Income(naledi, "3810"));
        Assert.Equal(4_875m, Income(naledi, "3817"));
        Assert.Equal(79_325m, naledi.GrossTaxable);
        Assert.Equal(9_750m, Deduction(naledi, "4001"));
        Assert.Equal(6_900m, Deduction(naledi, "4005"));
        Assert.Equal(4_875m, Deduction(naledi, "4472"));
        Assert.Equal(3_450m, Deduction(naledi, "4474"));
        Assert.Equal(4_800m, Deduction(naledi, "4582"));
        Assert.Equal(["4001", "4005", "4472", "4474", "4582"], naledi.Deductions.Select(d => d.Code));
        Assert.Equal(29_775m, naledi.TotalDeductions);
        Assert.Equal(16_996.33m, naledi.Paye);
        Assert.Equal(1_006.00m, naledi.MedicalCredit);
        Assert.Equal(16_996.33m + 354.24m + 683.75m, naledi.TotalTax);
    }

    [Fact]
    public void IncomeIsWholeRandRoundedDown()
    {
        CompanyData data = Company();
        December(data);

        ZaCertificate pieter = ZaCertificates.Build(data, 2027, "02", Edition()).Single(c => c.FirstNames == "Pieter");

        Assert.Equal(123m, Income(pieter, "3801"));
        Assert.Equal(29_523m, pieter.GrossTaxable);
        Assert.Equal(2_800m, Deduction(pieter, "4003"));
        Assert.Equal(1_400m, Deduction(pieter, "4473"));
        Assert.Equal(3_100m, Deduction(pieter, "4005"));
        Assert.Null(Deduction(pieter, "4474"));
        Assert.Equal(1_982.38m, pieter.Paye);
    }

    [Fact]
    public void KilometrePayAtTheRateMovesTo3702BesideTheTaxedPart()
    {
        CompanyData data = Company();
        Employee thabo = Find(data, "Thabo");
        Add(data, new DateTime(2026, 12, 24), Line(thabo, 12, 195m,
            [
                Item("3601", ZaPayItemKind.Salary, 7_200m),
                Item("3703", ZaPayItemKind.KilometrePay, 4_950m, inGross: false),
                Item("3722", ZaPayItemKind.KilometrePayTaxed, 550m, inGross: false),
            ],
            [Uif(77.50m, 7_750m), Sdl(77.50m)], 7_750m));

        ZaCertificate certificate = ZaCertificates.Build(data, 2027, "02", Edition()).Single();

        Assert.Null(Income(certificate, "3703"));
        Assert.Equal(4_950m, Income(certificate, "3702"));
        Assert.Equal(550m, Income(certificate, "3722"));
        Assert.Equal(0m, certificate.GrossNonTaxable);
        Assert.Equal(12_700m, certificate.GrossTaxable);
    }

    [Fact]
    public void KilometrePayAloneStaysUnder3703AsNonTaxable()
    {
        CompanyData data = Company();
        Employee thabo = Find(data, "Thabo");
        Add(data, new DateTime(2026, 12, 24), Line(thabo, 12, 195m,
            [Item("3601", ZaPayItemKind.Salary, 7_200m), Item("3703", ZaPayItemKind.KilometrePay, 990m, inGross: false)],
            [Uif(72.00m, 7_200m), Sdl(72.00m)], 7_200m));

        ZaCertificate certificate = ZaCertificates.Build(data, 2027, "02", Edition()).Single();

        Assert.Equal(990m, Income(certificate, "3703"));
        Assert.Equal(990m, certificate.GrossNonTaxable);
        Assert.Equal(7_200m, certificate.GrossTaxable);
    }

    [Fact]
    public void AnEmployersCouncilContributionIs3833InIncomeAnd4584InTheDeductions()
    {
        CompanyData data = Company();
        Employee thabo = Find(data, "Thabo");
        Add(data, new DateTime(2026, 12, 24), Line(thabo, 12, 195m,
            [Item("3601", ZaPayItemKind.Salary, 7_200m), Item("3833", ZaPayItemKind.OtherPay, 150m, inGross: false)],
            [Uif(73.50m, 7_350m), Sdl(73.50m), Fund(ZaStatutoryCodes.Union, "council", "Baking Council", 100m, 150m)], 7_350m));

        ZaCertificate certificate = ZaCertificates.Build(data, 2027, "02", Edition()).Single();

        Assert.Equal(150m, Income(certificate, "3833"));
        Assert.Equal([new ZaCertificateAmount("4584", 150m)], certificate.Deductions);
        Assert.Equal(150m, certificate.TotalDeductions);
    }

    [Fact]
    public void FiguresFromBeforeArgoBooksAreAdded()
    {
        CompanyData data = Company();
        Employee sipho = Find(data, "Sipho");
        sipho.Za!.BeforeArgo = new ZaBeforeArgo
        {
            TaxYear = 2027, PeriodsPaid = 2, ByCode = new() { ["3601"] = 10_800m }, UifEmployee = 108.00m, Sdl = 108.00m,
        };
        SiphoMonths(data, 4);

        ZaCertificate it3a = ZaCertificates.Build(data, 2027, "08", Edition()).Single();

        Assert.Equal(32_400m, Income(it3a, "3601"));
        Assert.Equal(6.0000m, it3a.PeriodsWorked);
        Assert.Equal(648.00m, it3a.Uif);
        Assert.Equal(324.00m, it3a.Sdl);
    }

    [Fact]
    public void AYearOfUnpaidLeaveGivesNoCertificate()
    {
        CompanyData data = Company();
        Employee sipho = Find(data, "Sipho");
        foreach (DateTime payDay in MonthlyPayDays.Take(6))
        {
            Add(data, payDay, Line(sipho, 12, 0m, [Item("3601", ZaPayItemKind.Salary, 5_400m), Item("3601", ZaPayItemKind.DaysWithoutPay, -5_400m)], []));
        }

        Assert.Equal(6, data.PayRuns.Count);
        Assert.Empty(ZaCertificates.Build(data, 2027, "08", Edition()));
    }

    [Fact]
    public void AnEmployeePaidOnlyBeforeArgoBooksStillGetsACertificate()
    {
        CompanyData data = Company();
        Employee sipho = Find(data, "Sipho");
        sipho.EndDate = new DateTime(2026, 4, 30);
        sipho.Za!.BeforeArgo = new ZaBeforeArgo { TaxYear = 2027, PeriodsPaid = 2, ByCode = new() { ["3601"] = 10_800m } };

        ZaCertificate it3a = ZaCertificates.Build(data, 2027, "02", Edition()).Single();

        Assert.Equal(sipho.Id, it3a.EmployeeId);
        Assert.Equal(10_800m, Income(it3a, "3601"));
        Assert.Equal(2.0000m, it3a.PeriodsWorked);
        Assert.Equal(new DateTime(2026, 4, 30), it3a.To);
    }

    [Fact]
    public void APartFirstMonthCountsAsItsShareOfAPeriodWorked()
    {
        CompanyData data = Company();
        Employee sipho = Find(data, "Sipho");
        sipho.StartDate = new DateTime(2026, 9, 15);
        PayRunLine september = Line(sipho, 12, 92.44m, [Item("3601", ZaPayItemKind.Salary, 2_880m)], [Uif(28.80m, 2_880m), Sdl(28.80m)], 2_880m);
        september.Za!.Tax.PeriodPortion = 0.5333m;
        Add(data, new DateTime(2026, 9, 25), september);
        foreach (DateTime payDay in new DateTime[] { new(2026, 10, 23), new(2026, 11, 25), new(2026, 12, 24) })
        {
            Add(data, payDay, Line(sipho, 12, 173.33m, [Item("3601", ZaPayItemKind.Salary, 5_400m)], [Uif(54.00m, 5_400m), Sdl(54.00m)], 5_400m));
        }

        ZaCertificate it3a = ZaCertificates.Build(data, 2027, "02", Edition()).Single();

        Assert.Equal(3.5333m, it3a.PeriodsWorked);
        Assert.Equal(new DateTime(2026, 9, 15), it3a.From);
    }

    #endregion

    #region Numbers

    [Fact]
    public void BuildingTwiceGivesTheSameNumbersAndIssuingMovesTheCounterByTheCount()
    {
        CompanyData data = Company(nextCertificate: 7);
        AyeshaToLeaving(data);
        SiphoMonths(data, 6);

        IReadOnlyList<ZaCertificate> first = ZaCertificates.Build(data, 2027, "02", Edition());
        IReadOnlyList<ZaCertificate> second = ZaCertificates.Build(data, 2027, "02", Edition());

        Assert.Equal([Prefix + "02" + "00000000000007", Prefix + "02" + "00000000000008"], first.Select(c => c.Number));
        Assert.Equal(first.Select(c => c.Number), second.Select(c => c.Number));
        Assert.Equal(7, data.ZaPayrollFilings!.NextCertificate);

        ZaCertificates.Issue(data, first, new DateTime(2027, 4, 10));

        Assert.Equal(9, data.ZaPayrollFilings.NextCertificate);
        Assert.Equal(first.Select(c => c.Number), data.ZaPayrollFilings.Certificates.Select(c => c.Number));
        Assert.Equal(first.Select(c => c.Number), ZaCertificates.Build(data, 2027, "02", Edition()).Select(c => c.Number));

        ZaCertificates.Issue(data, first, new DateTime(2027, 4, 11));

        Assert.Equal(9, data.ZaPayrollFilings.NextCertificate);
        Assert.Equal(2, data.ZaPayrollFilings.Certificates.Count);
    }

    [Fact]
    public void ACancelledCertificatesNumberIsNeverUsedAgain()
    {
        CompanyData data = Company(nextCertificate: 7);
        AyeshaToLeaving(data);
        ZaCertificates.Issue(data, [ZaCertificates.ForLeaver(data, Find(data, "Ayesha"), Edition())], new DateTime(2027, 2, 5));
        ZaIssuedCertificate issued = data.ZaPayrollFilings!.Certificates.Single();
        issued.Cancelled = true;
        data.ZaPayrollFilings.NextCertificate = 7;

        ZaCertificate again = ZaCertificates.ForLeaver(data, Find(data, "Ayesha"), Edition());

        Assert.NotEqual(issued.Number, again.Number);
        Assert.Equal(Prefix + "02" + "00000000000008", again.Number);
    }

    [Fact]
    public void ALeaverOnTheInterimFileIsGivenTheAnnualPeriodAndKeepsTheNumber()
    {
        CompanyData data = Company();
        SiphoMonths(data, 5);
        Employee sipho = Find(data, "Sipho");
        sipho.EndDate = new DateTime(2026, 7, 31);
        sipho.Za!.Leaving = new ZaLeaving { LastDay = new DateTime(2026, 7, 31), Status = "06" };

        ZaCertificate interim = ZaCertificates.Build(data, 2027, "08", Edition()).Single();
        ZaCertificates.Issue(data, [interim], new DateTime(2026, 10, 20));
        ZaCertificate annual = ZaCertificates.Build(data, 2027, "02", Edition()).Single();

        Assert.Equal("02", interim.Period);
        Assert.Equal(Prefix + "02" + "00000000000001", interim.Number);
        Assert.Equal(new DateTime(2026, 7, 31), interim.To);
        Assert.Equal(interim.Number, annual.Number);
    }

    #endregion

    #region Missing

    [Fact]
    public void AnEmployeeWithoutAHomePostalCodeIsAskedForIt()
    {
        CompanyData data = Company();
        SiphoMonths(data, 6);
        Employee sipho = Find(data, "Sipho");
        sipho.Za!.Residential = sipho.Za.Residential with { PostalCode = null };

        IReadOnlyList<string> missing = ZaCertificates.Missing(ZaCertificates.Build(data, 2027, "08", Edition()).Single());

        Assert.Equal([ZaCertificates.MissingHomePostalCode], missing);
        Assert.Equal("Add Sipho Dlamini's home postal code.", string.Format(missing[0], "Sipho Dlamini"));
    }

    [Fact]
    public void ABusinessWithoutAPayeReferenceIsAskedForIt()
    {
        CompanyData data = Company();
        SiphoMonths(data, 6);
        data.Settings.Company.ZaPayroll!.PayeReference = " ";

        ZaCertificate it3a = ZaCertificates.Build(data, 2027, "08", Edition()).Single();

        Assert.Equal("202708" + "00000000000001", it3a.Number);
        Assert.Equal([ZaCertificates.MissingPayeReference], ZaCertificates.Missing(it3a));
    }

    [Fact]
    public void AnIrp5NeedsAValidIncomeTaxNumberAndABankBranchCode()
    {
        CompanyData data = Company(nextCertificate: 7);
        AyeshaToLeaving(data);
        Employee ayesha = Find(data, "Ayesha");
        ayesha.Za!.IncomeTaxNumber = null;
        ayesha.Za.BranchCode = "2506";

        IReadOnlyList<string> missing = ZaCertificates.Missing(ZaCertificates.ForLeaver(data, ayesha, Edition()));

        Assert.Contains(ZaCertificates.MissingTaxNumber, missing);
        Assert.Contains(ZaCertificates.MissingBranchCode, missing);
    }

    [Fact]
    public void AnSaIdHolderWithoutTheirIdNumberIsAskedForItNotAPassport()
    {
        CompanyData data = Company();
        SiphoMonths(data, 6);
        Find(data, "Sipho").Za!.IdNumber = null;

        IReadOnlyList<string> missing = ZaCertificates.Missing(ZaCertificates.Build(data, 2027, "08", Edition()).Single());

        Assert.Equal([ZaCertificates.MissingIdNumber], missing);
    }

    [Fact]
    public void APassportHolderWithoutTheirPassportIsAskedForItNotAnIdNumber()
    {
        CompanyData data = Company();
        SiphoMonths(data, 6);
        ZaEmployee sipho = Find(data, "Sipho").Za!;
        (sipho.Identity, sipho.IdNumber, sipho.PassportNumber, sipho.PassportCountry) = (ZaIdentityKind.Passport, null, null, "ZWE");

        IReadOnlyList<string> missing = ZaCertificates.Missing(ZaCertificates.Build(data, 2027, "08", Edition()).Single());

        Assert.Equal([ZaCertificates.MissingPassport], missing);
    }

    [Fact]
    public void ASouthAfricanOnAPassportIsAskedForTheirIdNumberWhichTheCertificateThenCarries()
    {
        CompanyData data = Company();
        SiphoMonths(data, 6);
        ZaEmployee sipho = Find(data, "Sipho").Za!;
        (sipho.Identity, sipho.IdNumber, sipho.PassportNumber, sipho.PassportCountry) = (ZaIdentityKind.Passport, null, "A01234567", "ZAF");

        Assert.Equal([ZaCertificates.MissingIdNumber], ZaCertificates.Missing(ZaCertificates.Build(data, 2027, "08", Edition()).Single()));

        sipho.IdNumber = "0204205822081";
        ZaCertificate it3a = ZaCertificates.Build(data, 2027, "08", Edition()).Single();

        Assert.Empty(ZaCertificates.Missing(it3a));
        Assert.Equal(("0204205822081", "A01234567", "ZAF"), (it3a.IdNumber, it3a.PassportNumber, it3a.PassportCountry));
    }

    [Fact]
    public void AnIt3aBelowTheThresholdNeedsNoIncomeTaxNumber()
    {
        CompanyData data = Company();
        SiphoMonths(data, 6);
        Find(data, "Sipho").Za!.IncomeTaxNumber = null;

        Assert.Empty(ZaCertificates.Missing(ZaCertificates.Build(data, 2027, "08", Edition()).Single()));
    }

    [Fact]
    public void ASeveranceDirectiveCarriesItsIssueDateSourceCodeAndAmountAndNeedsTheDate()
    {
        CompanyData data = Company(nextCertificate: 7);
        AyeshaToLeaving(data);
        Employee ayesha = Find(data, "Ayesha");
        var severance = new ZaSeverance { DirectiveNumber = "7012345", Amount = 30_000.40m, Tax = 2_500.00m };
        data.PayRuns[^1].Lines.Single(l => l.EmployeeId == ayesha.Id).Za!.Severance = severance;

        ZaCertificate undated = ZaCertificates.ForLeaver(data, ayesha, Edition());
        severance.DirectiveIssuedOn = new DateTime(2027, 1, 20);
        ZaCertificate dated = ZaCertificates.ForLeaver(data, ayesha, Edition());

        Assert.Equal([new ZaCertificateDirective("7012345", null, "3901", 30_000m)], undated.Directives);
        Assert.Contains(ZaCertificates.MissingDirectiveIssueDate, ZaCertificates.Missing(undated));
        Assert.Equal([new ZaCertificateDirective("7012345", new DateTime(2027, 1, 20), "3901", 30_000m)], dated.Directives);
        Assert.DoesNotContain(ZaCertificates.MissingDirectiveIssueDate, ZaCertificates.Missing(dated));
    }

    #endregion
}
