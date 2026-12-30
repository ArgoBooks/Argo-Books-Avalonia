using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Fynbos Bakery's interim EMP501 for 2026/27: the EMP201s month by month against what was paid and what the certificates say.</summary>
public class ZaEmp501Tests
{
    private const string Interim = "08";

    private readonly CompanyData _bakery = ZaOwedTestRuns.InterimCompany();

    private ZaEmp501Summary Summary(IReadOnlyList<ZaCertificate>? certificates = null) =>
        ZaEmp501.Summary(_bakery, 2027, Interim, ZaOwedTestRuns.EditionFor, certificates);

    private static ZaCertificate[] Certificates(decimal paye, decimal sdl, decimal uif) =>
    [
        new() { Paye = 130_000.00m, Sdl = 7_000.00m, Uif = 8_000.00m },
        new() { Paye = paye - 130_000.00m, Sdl = sdl - 7_000.00m, Uif = uif - 8_000.00m },
    ];

    [Fact]
    public void TheInterimMonthsAreDesignZ12AndEverythingMatches()
    {
        ZaEmp501Summary summary = Summary();

        Assert.Equal((2027, Interim), (summary.TaxYear, summary.Period));
        Assert.Equal(
        [
            new ZaEmp501Month(new DateTime(2026, 3, 1), 21_722.87m, 1_302.49m, 1_314.72m, 1_725.00m, 22_615.08m),
            new ZaEmp501Month(new DateTime(2026, 4, 1), 21_721.19m, 1_302.43m, 1_314.72m, 1_725.00m, 22_613.34m),
            new ZaEmp501Month(new DateTime(2026, 5, 1), 21_719.51m, 1_302.36m, 1_314.72m, 1_725.00m, 22_611.59m),
            new ZaEmp501Month(new DateTime(2026, 6, 1), 21_719.13m, 1_302.35m, 1_314.72m, 1_725.00m, 22_611.20m),
            new ZaEmp501Month(new DateTime(2026, 7, 1), 21_717.40m, 1_366.28m, 1_442.72m, 2_550.00m, 21_976.40m),
            new ZaEmp501Month(new DateTime(2026, 8, 1), 21_715.66m, 1_353.42m, 1_417.12m, 3_112.50m, 21_373.70m),
        ], summary.Months);
        Assert.Equal(130_315.76m, summary.Months.Sum(m => m.Paye));
        Assert.Equal(7_929.33m, summary.Months.Sum(m => m.Sdl));
        Assert.Equal(8_118.72m, summary.Months.Sum(m => m.Uif));
        Assert.Equal(12_562.50m, summary.Months.Sum(m => m.Eti));
        Assert.Equal(133_801.31m, summary.Months.Sum(m => m.Paid));
        Assert.Equal((130_315.76m, 7_929.33m, 8_118.72m), (summary.CertificatePaye, summary.CertificateSdl, summary.CertificateUif));
        Assert.Empty(summary.Differences);
    }

    [Fact]
    public void EachMonthsEtiIsWhatTheRunsWorkOut()
    {
        Assert.Equal(
            [1_725.00m, 1_725.00m, 1_725.00m, 1_725.00m, 2_550.00m, 3_112.50m],
            Enumerable.Range(3, 6).Select(m => ZaEmp201.For(_bakery, new DateTime(2026, m, 1), ZaOwedTestRuns.EditionFor).Eti.Calculated));
    }

    [Fact]
    public void CertificatesMatchingTheEmp201sShowNoDifference()
    {
        Assert.Empty(Summary(Certificates(130_315.76m, 7_929.33m, 8_118.72m)).Differences);
    }

    [Fact]
    public void FourCentsMorePayeOnTheCertificatesIsNamed()
    {
        ZaEmp501Summary summary = Summary(Certificates(130_315.80m, 7_929.33m, 8_118.72m));

        Assert.Equal(130_315.80m, summary.CertificatePaye);
        Assert.Equal(["PAYE on certificates is R0.04 more than on the EMP201s for August 2026."], summary.Differences);
    }

    [Fact]
    public void LessSdlAndMoreUifAreNamedToo()
    {
        ZaEmp501Summary summary = Summary(Certificates(130_315.76m, 7_928.33m, 8_218.72m));

        Assert.Equal(
        [
            "SDL on certificates is R1.00 less than on the EMP201s for August 2026.",
            "UIF on certificates is R100.00 more than on the EMP201s for August 2026.",
        ], summary.Differences);
    }

    [Fact]
    public void TaxFromBeforeArgoBooksIsInTheCertificateTotalsButNotADifference()
    {
        ZaOwedTestRuns.Find(_bakery, "Sipho").Za!.BeforeArgo = new ZaBeforeArgo { TaxYear = 2027, PeriodsPaid = 1, Paye = 0.04m };

        ZaEmp501Summary summary = Summary();

        Assert.Equal(130_315.80m, summary.CertificatePaye);
        Assert.Empty(summary.Differences);
    }

    [Fact]
    public void PayrollStartedInJuneWithMarchToMayTypedOnBeforeArgoShowsNoDifference()
    {
        _bakery.PayRuns.RemoveAll(r => r.PayDate < new DateTime(2026, 6, 1));
        _bakery.ZaPayrollFilings!.Payments.RemoveAll(p => p.PeriodStart < new DateTime(2026, 6, 1));
        ZaOwedTestRuns.Find(_bakery, "Naledi").Za!.BeforeArgo = new ZaBeforeArgo
        {
            TaxYear = 2027, PeriodsPaid = 3, Paye = 65_163.57m, Sdl = 3_907.28m, UifEmployee = 1_972.08m,
        };

        ZaEmp501Summary summary = Summary();

        Assert.Equal((130_315.76m, 7_929.33m, 8_118.72m), (summary.CertificatePaye, summary.CertificateSdl, summary.CertificateUif));
        Assert.Empty(summary.Differences);
    }

    [Fact]
    public void SeveranceTaxOnACertificateCountsAsPayeAgainstTheEmp201s()
    {
        ZaCertificate[] certificates = Certificates(130_315.76m, 7_929.33m, 8_118.72m);
        certificates[0].Paye -= 5_000.00m;
        certificates[0].Severance = 5_000.00m;

        ZaEmp501Summary summary = Summary(certificates);

        Assert.Equal(130_315.76m, summary.CertificatePaye);
        Assert.Empty(summary.Differences);
    }

    [Fact]
    public void AMonthNotPaidInFullIsNamed()
    {
        _bakery.ZaPayrollFilings!.Payments.RemoveAll(p => p.PeriodStart == new DateTime(2026, 7, 1));

        ZaEmp501Summary summary = Summary();

        Assert.Equal(0m, summary.Months.Single(m => m.Month.Month == 7).Paid);
        Assert.Equal(["Paid to SARS for July 2026 is R21,976.40 less than the EMP201."], summary.Differences);
    }

    [Fact]
    public void TheAnnualReconciliationCoversTwelveMonths()
    {
        ZaEmp501Summary summary = ZaEmp501.Summary(_bakery, 2027, "02", ZaOwedTestRuns.EditionFor);

        Assert.Equal(12, summary.Months.Count);
        Assert.Equal(new DateTime(2027, 2, 1), summary.Months[^1].Month);
        Assert.Equal(130_315.76m, summary.Months.Sum(m => m.Paye));
        Assert.Empty(summary.Differences);
    }
}
