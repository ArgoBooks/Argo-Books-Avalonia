using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>Which CPF table and age band an employee's month uses, against CPF Board's rules and examples, and every band's published maximum on ordinary wages.</summary>
public class SgCpfTablesTests
{
    private static SgCpfRates Rates(int year) => SgCpfTestRates.For(year);

    private static SgEmployee Citizen(DateTime born) => new() { Citizenship = SgCitizenship.Citizen, DateOfBirth = born };

    private static SgEmployee Pr(DateTime since, SgPrRates rates = SgPrRates.Graduated) => new()
    {
        Citizenship = SgCitizenship.PermanentResident,
        PrSince = since,
        PrRates = rates,
        DateOfBirth = new DateTime(1990, 3, 3),
    };

    // Only 2026 and 2027 are typed in; a later month's table choice doesn't depend on the year's rates.
    private static SgCpfRate Rate(SgEmployee sg, int year, int month) =>
        SgCpfTables.RateFor(Rates(Math.Min(year, 2027)), sg, new DateTime(year, month, 1)) ?? throw new InvalidOperationException("No CPF rate.");

    [Theory]
    [InlineData(2026, 8, "2")]
    [InlineData(2026, 9, "3")]
    [InlineData(2027, 8, "3")]
    [InlineData(2027, 9, "1")]
    public void ChenBecomesAPermanentResidentOn10August2025(int year, int month, string table)
    {
        Assert.Equal(table, Rate(Pr(new DateTime(2025, 8, 10)), year, month).TableId);
    }

    [Theory]
    [InlineData(2026, 1, "2")]
    [InlineData(2027, 1, "2")]
    [InlineData(2027, 2, "3")]
    [InlineData(2028, 1, "3")]
    [InlineData(2028, 2, "1")]
    public void CpfsExampleOfPermanentResidenceOn15January2026(int year, int month, string table)
    {
        Assert.Equal(table, Rate(Pr(new DateTime(2026, 1, 15)), year, month).TableId);
    }

    [Theory]
    [InlineData(SgPrRates.FullEmployerGraduatedEmployee, 2026, 3, "4")]
    [InlineData(SgPrRates.FullEmployerGraduatedEmployee, 2027, 3, "5")]
    [InlineData(SgPrRates.FullEmployerGraduatedEmployee, 2028, 3, "1")]
    [InlineData(SgPrRates.Full, 2026, 3, "1")]
    [InlineData(SgPrRates.Full, 2027, 3, "1")]
    public void TheHigherRatesAPermanentResidentCanApplyFor(SgPrRates rates, int year, int month, string table)
    {
        Assert.Equal(table, Rate(Pr(new DateTime(2026, 1, 15), rates), year, month).TableId);
    }

    [Fact]
    public void ACitizenUsesTable1()
    {
        SgCpfRate rate = Rate(Citizen(new DateTime(1980, 6, 2)), 2026, 10);

        Assert.Equal("1", rate.TableId);
        Assert.Equal("55 and below", rate.Band);
        Assert.Equal(17m, rate.Employer);
        Assert.Equal(20m, rate.Employee);
        Assert.Equal(60m, rate.PhaseIn);
    }

    [Fact]
    public void ForeignersAndCitizensWithNoDateOfBirthHaveNoRate()
    {
        var rizal = new SgEmployee { Citizenship = SgCitizenship.Foreigner, Pass = SgPass.WorkPermit, DateOfBirth = new DateTime(1995, 5, 5) };
        var noBirthday = new SgEmployee { Citizenship = SgCitizenship.Citizen };

        Assert.Null(SgCpfTables.RateFor(Rates(2026), rizal, new DateTime(2026, 12, 1)));
        Assert.Null(SgCpfTables.RateFor(Rates(2026), noBirthday, new DateTime(2026, 12, 1)));
    }

    [Fact]
    public void APermanentResidentWithNoPrDateHasNoRate()
    {
        var pr = new SgEmployee { Citizenship = SgCitizenship.PermanentResident, DateOfBirth = new DateTime(1990, 3, 3) };

        Assert.Null(SgCpfTables.RateFor(Rates(2026), pr, new DateTime(2026, 12, 1)));
    }

    [Fact]
    public void AMonthBeforeThePrDateHasNoRateAndTheMonthOfItUsesThe1stYearTable()
    {
        SgEmployee pr = Pr(new DateTime(2026, 1, 15));

        Assert.Null(SgCpfTables.RateFor(Rates(2026), pr, new DateTime(2025, 12, 1)));
        Assert.Equal("2", Rate(pr, 2026, 1).TableId);
    }

    [Theory]
    [InlineData(2025, 8, 1)]
    [InlineData(2026, 8, 1)]
    [InlineData(2026, 9, 2)]
    [InlineData(2027, 8, 2)]
    [InlineData(2027, 9, 3)]
    [InlineData(2030, 1, 3)]
    public void PrYears(int year, int month, int prYear)
    {
        Assert.Equal(prYear, SgCpfTables.PrYear(new DateTime(2025, 8, 10), new DateTime(year, month, 1)));
    }

    [Theory]
    [InlineData(2026, 1, 0)]
    [InlineData(2026, 2, 55)]
    [InlineData(2031, 1, 55)]
    [InlineData(2031, 2, 60)]
    [InlineData(2036, 2, 65)]
    [InlineData(2041, 1, 65)]
    [InlineData(2041, 2, 70)]
    public void TheBandChangesOnThe1stOfTheMonthAfterTheBirthday(int year, int month, int ageAbove)
    {
        Assert.Equal(ageAbove, SgCpfTables.AgeAbove(new DateTime(1971, 1, 13), new DateTime(year, month, 1)));
    }

    [Fact]
    public void CpfsExampleOfA55thBirthdayOn13January2026()
    {
        SgEmployee sg = Citizen(new DateTime(1971, 1, 13));

        Assert.Equal("55 and below", Rate(sg, 2026, 1).Band);
        Assert.Equal("Above 55 to 60", Rate(sg, 2026, 2).Band);
    }

    [Fact]
    public void ArjunTurns60On20November2026AndHisRatesRiseIn2027()
    {
        SgEmployee arjun = Citizen(new DateTime(1966, 11, 20));

        SgCpfRate november = Rate(arjun, 2026, 11);
        SgCpfRate december = Rate(arjun, 2026, 12);
        SgCpfRate january = Rate(arjun, 2027, 1);

        Assert.Equal(("Above 55 to 60", 16m, 18m), (november.Band, november.Employer, november.Employee));
        Assert.Equal(("Above 60 to 65", 12.5m, 12.5m), (december.Band, december.Employer, december.Employee));
        Assert.Equal(("Above 60 to 65", 13m, 13m), (january.Band, january.Employer, january.Employee));
    }

    [Fact]
    public void TheGraduatedTablesStopAtAbove65()
    {
        SgEmployee pr = Pr(new DateTime(2026, 1, 15));
        pr.DateOfBirth = new DateTime(1950, 5, 1);

        SgCpfRate rate = Rate(pr, 2026, 6);

        Assert.Equal("2", rate.TableId);
        Assert.Equal("Above 65", rate.Band);
        Assert.Equal(3.5m, rate.Employer);
        Assert.Equal(5m, rate.Employee);
    }

    [Theory]
    [InlineData(2026, "1", 0, 2_960, 1_600)]
    [InlineData(2026, "1", 55, 2_720, 1_440)]
    [InlineData(2026, "1", 60, 2_000, 1_000)]
    [InlineData(2026, "1", 65, 1_320, 600)]
    [InlineData(2026, "1", 70, 1_000, 400)]
    [InlineData(2026, "2", 0, 720, 400)]
    [InlineData(2026, "2", 55, 720, 400)]
    [InlineData(2026, "2", 60, 680, 400)]
    [InlineData(2026, "2", 65, 680, 400)]
    [InlineData(2026, "3", 0, 1_920, 1_200)]
    [InlineData(2026, "3", 55, 1_480, 1_000)]
    [InlineData(2026, "3", 60, 880, 600)]
    [InlineData(2026, "3", 65, 680, 400)]
    [InlineData(2026, "4", 0, 1_760, 400)]
    [InlineData(2026, "4", 55, 1_680, 400)]
    [InlineData(2026, "4", 60, 1_400, 400)]
    [InlineData(2026, "4", 65, 1_120, 400)]
    [InlineData(2026, "4", 70, 1_000, 400)]
    [InlineData(2026, "5", 0, 2_560, 1_200)]
    [InlineData(2026, "5", 55, 2_280, 1_000)]
    [InlineData(2026, "5", 60, 1_600, 600)]
    [InlineData(2026, "5", 65, 1_120, 400)]
    [InlineData(2026, "5", 70, 1_000, 400)]
    [InlineData(2027, "1", 0, 2_960, 1_600)]
    [InlineData(2027, "1", 55, 2_840, 1_520)]
    [InlineData(2027, "1", 60, 2_080, 1_040)]
    [InlineData(2027, "1", 65, 1_320, 600)]
    [InlineData(2027, "1", 70, 1_000, 400)]
    [InlineData(2027, "2", 0, 720, 400)]
    [InlineData(2027, "2", 55, 720, 400)]
    [InlineData(2027, "2", 60, 680, 400)]
    [InlineData(2027, "2", 65, 680, 400)]
    [InlineData(2027, "3", 0, 1_920, 1_200)]
    [InlineData(2027, "3", 55, 1_480, 1_000)]
    [InlineData(2027, "3", 60, 880, 600)]
    [InlineData(2027, "3", 65, 680, 400)]
    [InlineData(2027, "4", 0, 1_760, 400)]
    [InlineData(2027, "4", 55, 1_720, 400)]
    [InlineData(2027, "4", 60, 1_440, 400)]
    [InlineData(2027, "4", 65, 1_120, 400)]
    [InlineData(2027, "4", 70, 1_000, 400)]
    [InlineData(2027, "5", 0, 2_560, 1_200)]
    [InlineData(2027, "5", 55, 2_320, 1_000)]
    [InlineData(2027, "5", 60, 1_640, 600)]
    [InlineData(2027, "5", 65, 1_120, 400)]
    [InlineData(2027, "5", 70, 1_000, 400)]
    public void EveryBandGivesCpfsPublishedMaximumOnOrdinaryWages(int year, string tableId, int ageAbove, int maxTotal, int maxEmployee)
    {
        SgCpfRates rates = Rates(year);
        SgCpfBand band = rates.Tables.Single(t => t.Id == tableId).Bands.Single(b => b.AgeAbove == ageAbove);
        var rate = new SgCpfRate(tableId, band.Label, band.Employer, band.Employee, band.PhaseIn);

        SgCpfAmount cpf = SgCpf.Contribution(rates, rate, 9_500m, 0m, 0m);

        Assert.Equal(maxTotal, cpf.Total);
        Assert.Equal(maxEmployee, cpf.Employee);
    }
}
