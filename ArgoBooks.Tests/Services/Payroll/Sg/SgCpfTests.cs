using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>One month's CPF, against CPF Board's AW ceiling examples, the band examples and every CPF figure of the sample bakery's staff.</summary>
public class SgCpfTests
{
    private static readonly SgEmployee Farah = new() { Citizenship = SgCitizenship.Citizen, DateOfBirth = new DateTime(1978, 3, 14) };
    private static readonly SgEmployee Tan = new() { Citizenship = SgCitizenship.Citizen, DateOfBirth = new DateTime(1980, 6, 2) };
    private static readonly SgEmployee Nurul = new() { Citizenship = SgCitizenship.Citizen, DateOfBirth = new DateTime(1988, 9, 21) };
    private static readonly SgEmployee Arjun = new() { Citizenship = SgCitizenship.Citizen, DateOfBirth = new DateTime(1966, 11, 20) };
    private static readonly SgEmployee Daniel = new() { Citizenship = SgCitizenship.Citizen, DateOfBirth = new DateTime(2004, 2, 9) };

    private static readonly SgEmployee Chen = new()
    {
        Citizenship = SgCitizenship.PermanentResident,
        PrSince = new DateTime(2025, 8, 10),
        PrRates = SgPrRates.Graduated,
        DateOfBirth = new DateTime(1990, 3, 3),
    };

    private static readonly SgEmployee Rizal = new()
    {
        Citizenship = SgCitizenship.Foreigner,
        Pass = SgPass.WorkPermit,
        DateOfBirth = new DateTime(1995, 5, 5),
    };

    private static SgCpfRates Rates(int year) => SgCpfTestRates.For(year);

    private static SgCpfRate Band(int year, int ageAbove)
    {
        SgCpfBand band = Rates(year).Tables.Single(t => t.Id == "1").Bands.Single(b => b.AgeAbove == ageAbove);
        return new SgCpfRate("1", band.Label, band.Employer, band.Employee, band.PhaseIn);
    }

    private static void AssertCpf(SgCpfAmount cpf, decimal total, decimal employee, decimal employer)
    {
        Assert.Equal(total, cpf.Total);
        Assert.Equal(employee, cpf.Employee);
        Assert.Equal(employer, cpf.Employer);
    }

    private static SgCpfAmount For(int year, int ageAbove, decimal ow, decimal aw = 0m, decimal awCeilingLeft = 0m) =>
        SgCpf.Contribution(Rates(year), Band(year, ageAbove), ow, aw, awCeilingLeft);

    [Theory]
    [InlineData(2026, 0, "50.00", 0, 0, 0)]
    [InlineData(2026, 0, "50.01", 9, 0, 9)]
    [InlineData(2026, 0, "450", 77, 0, 77)]
    [InlineData(2026, 0, "600", 162, 60, 102)]
    [InlineData(2026, 0, "633.33", 188, 79, 109)]
    [InlineData(2026, 0, "750", 278, 150, 128)]
    [InlineData(2026, 55, "700", 220, 108, 112)]
    [InlineData(2027, 55, "700", 230, 114, 116)]
    [InlineData(2026, 60, "633.33", 129, 49, 80)]
    [InlineData(2027, 60, "633.33", 134, 51, 83)]
    [InlineData(2026, 65, "600", 77, 22, 55)]
    [InlineData(2026, 70, "700", 83, 30, 53)]
    [InlineData(2026, 0, "5123.45", 1_896, 1_024, 872)]
    [InlineData(2026, 60, "3333", 833, 416, 417)]
    [InlineData(2027, 55, "8000", 2_840, 1_520, 1_320)]
    [InlineData(2027, 60, "8000", 2_080, 1_040, 1_040)]
    public void TheBandExamples(int year, int ageAbove, string wages, int total, int employee, int employer)
    {
        AssertCpf(For(year, ageAbove, decimal.Parse(wages, System.Globalization.CultureInfo.InvariantCulture)), total, employee, employer);
    }

    [Fact]
    public void AwExample1January()
    {
        SgCpfAmount cpf = For(2026, 0, 9_000m, 12_000m, 6_000m);

        Assert.Equal(8_000m, cpf.OwSubject);
        Assert.Equal(6_000m, cpf.AwSubject);
        AssertCpf(cpf, 5_180m, 2_800m, 2_380m);
    }

    [Fact]
    public void AwExample1FebruaryToDecember()
    {
        AssertCpf(For(2026, 0, 9_000m), 2_960m, 1_600m, 1_360m);
        AssertCpf(For(2026, 0, 9_000m, 10_000m, 0m), 2_960m, 1_600m, 1_360m);
    }

    [Fact]
    public void AwExample2()
    {
        AssertCpf(For(2026, 0, 4_500m), 1_665m, 900m, 765m);
        AssertCpf(For(2026, 0, 4_500m, 5_000m, 48_000m), 3_515m, 1_900m, 1_615m);
        AssertCpf(For(2026, 0, 4_500m, 40_000m, 43_000m), 16_465m, 8_900m, 7_565m);

        SgCpfAmount december = For(2026, 0, 4_500m, 55_000m, 3_000m);
        Assert.Equal(3_000m, december.AwSubject);
        AssertCpf(december, 2_775m, 1_500m, 1_275m);
    }

    [Fact]
    public void AwExample9JanuaryAndFebruary()
    {
        AssertCpf(For(2026, 0, 10_000m, 2_850.60m, 6_000m), 4_015m, 2_170m, 1_845m);

        SgCpfAmount february = For(2026, 0, 10_000m, 3_753.82m, 3_149.40m);
        Assert.Equal(3_149.40m, february.AwSubject);
        AssertCpf(february, 4_125m, 2_229m, 1_896m);
    }

    [Fact]
    public void AwExample9JulyAfterLeaving()
    {
        SgCpfAmount july = For(2026, 0, 0m, 62_372.64m, 16_372.64m);

        Assert.Equal(16_372.64m, july.AwSubject);
        AssertCpf(july, 6_058m, 3_274m, 2_784m);
    }

    [Fact]
    public void AwExample16TheBandGoesByWagesBeforeTheAwCeiling()
    {
        AssertCpf(For(2026, 0, 500m, 22_000m, 96_000m), 8_325m, 4_500m, 3_825m);
        AssertCpf(For(2026, 0, 500m, 30_000m, 100m), 222m, 120m, 102m);
        AssertCpf(For(2026, 0, 500m, 2_000m, 0m), 185m, 100m, 85m);
    }

    [Fact]
    public void AwExample10TheBandChangesTheMonthAfterThe55thBirthday()
    {
        var sg = new SgEmployee { Citizenship = SgCitizenship.Citizen, DateOfBirth = new DateTime(1971, 6, 15) };
        SgCpfRates rates = Rates(2026);

        SgCpfRate june = SgCpfTables.RateFor(rates, sg, new DateTime(2026, 6, 1))!;
        SgCpfRate july = SgCpfTables.RateFor(rates, sg, new DateTime(2026, 7, 1))!;

        AssertCpf(SgCpf.Contribution(rates, june, 10_000m, 0m, 0m), 2_960m, 1_600m, 1_360m);
        AssertCpf(SgCpf.Contribution(rates, july, 10_000m, 0m, 0m), 2_720m, 1_440m, 1_280m);
    }

    [Fact]
    public void MomsPayslipSample()
    {
        AssertCpf(For(2026, 0, 2_578.70m, 3_000m, 102_000m), 2_064m, 1_115m, 949m);
    }

    [Fact]
    public void TansDecemberWagesWithASecondRunsBonus()
    {
        AssertCpf(For(2026, 0, 5_200m, 6_200m, 39_600m), 4_218m, 2_280m, 1_938m);
    }

    private static (SgCpfRate Rate, SgCpfAmount Cpf) Month(SgEmployee sg, DateTime wageMonth, decimal ow, decimal aw = 0m, decimal owSubjectEarlier = 0m)
    {
        SgCpfRates rates = Rates(wageMonth.Year);
        SgCpfRate rate = SgCpfTables.RateFor(rates, sg, wageMonth) ?? throw new InvalidOperationException("No CPF rate.");
        decimal left = SgAwCeiling.Estimate(rates, owSubjectEarlier, Math.Min(ow, rates.OwCeiling), 13 - wageMonth.Month, 0m);
        return (rate, SgCpf.Contribution(rates, rate, ow, aw, left));
    }

    [Fact]
    public void TheSampleStaffInOctober()
    {
        var october = new DateTime(2026, 10, 1);

        var farah = Month(Farah, october, 9_000m);
        var tan = Month(Tan, october, 5_200m);
        var nurul = Month(Nurul, october, 3_350m);
        var arjun = Month(Arjun, october, 2_400m);
        var chen = Month(Chen, october, 4_000m);
        var daniel = Month(Daniel, october, 1_200m);

        AssertCpf(farah.Cpf, 2_960m, 1_600m, 1_360m);
        Assert.Equal(8_000m, farah.Cpf.OwSubject);
        AssertCpf(tan.Cpf, 1_924m, 1_040m, 884m);
        AssertCpf(nurul.Cpf, 1_240m, 670m, 570m);
        AssertCpf(arjun.Cpf, 816m, 432m, 384m);
        Assert.Equal(("1", "Above 55 to 60"), (arjun.Rate.TableId, arjun.Rate.Band));
        AssertCpf(chen.Cpf, 960m, 600m, 360m);
        Assert.Equal(("3", "55 and below"), (chen.Rate.TableId, chen.Rate.Band));
        AssertCpf(daniel.Cpf, 444m, 240m, 204m);
        Assert.Null(SgCpfTables.RateFor(Rates(2026), Rizal, october));

        SgCpfAmount[] all = [farah.Cpf, tan.Cpf, nurul.Cpf, arjun.Cpf, chen.Cpf, daniel.Cpf];
        Assert.Equal(8_344m, all.Sum(c => c.Total));
        Assert.Equal(4_582m, all.Sum(c => c.Employee));
        Assert.Equal(3_762m, all.Sum(c => c.Employer));
    }

    [Fact]
    public void TheSampleStaffInDecember()
    {
        var december = new DateTime(2026, 12, 1);

        var farah = Month(Farah, december, 9_000m, 9_000m, owSubjectEarlier: 8_000m * 11);
        var tan = Month(Tan, december, 5_200m, 5_200m, owSubjectEarlier: 5_200m * 11);
        var nurul = Month(Nurul, december, 3_350m, 3_200m, owSubjectEarlier: 3_350m * 11);
        var arjun = Month(Arjun, december, 2_588.90m, 2_400m, owSubjectEarlier: 2_400m * 11);
        var chen = Month(Chen, december, 4_000m);
        var daniel = Month(Daniel, december, 1_200m);

        Assert.Equal(8_000m, farah.Cpf.OwSubject);
        Assert.Equal(6_000m, farah.Cpf.AwSubject);
        AssertCpf(farah.Cpf, 5_180m, 2_800m, 2_380m);
        Assert.Equal(5_200m, tan.Cpf.AwSubject);
        AssertCpf(tan.Cpf, 3_848m, 2_080m, 1_768m);
        Assert.Equal(3_200m, nurul.Cpf.AwSubject);
        AssertCpf(nurul.Cpf, 2_424m, 1_310m, 1_114m);
        Assert.Equal(2_400m, arjun.Cpf.AwSubject);
        Assert.Equal(("1", "Above 60 to 65"), (arjun.Rate.TableId, arjun.Rate.Band));
        AssertCpf(arjun.Cpf, 1_247m, 623m, 624m);
        AssertCpf(chen.Cpf, 960m, 600m, 360m);
        AssertCpf(daniel.Cpf, 444m, 240m, 204m);
        Assert.Null(SgCpfTables.RateFor(Rates(2026), Rizal, december));

        SgCpfAmount[] all = [farah.Cpf, tan.Cpf, nurul.Cpf, arjun.Cpf, chen.Cpf, daniel.Cpf];
        Assert.Equal(14_103m, all.Sum(c => c.Total));
        Assert.Equal(7_653m, all.Sum(c => c.Employee));
        Assert.Equal(6_450m, all.Sum(c => c.Employer));
    }

    [Fact]
    public void ArjunInJanuary2027()
    {
        var arjun = Month(Arjun, new DateTime(2027, 1, 1), 2_400m);

        Assert.Equal(("Above 60 to 65", 13m, 13m), (arjun.Rate.Band, arjun.Rate.Employer, arjun.Rate.Employee));
        AssertCpf(arjun.Cpf, 624m, 312m, 312m);
    }

    [Fact]
    public void NoCpfOnWagesOf50OrLessWhateverTheAw()
    {
        SgCpfAmount cpf = For(2026, 0, 30m, 20m, 6_000m);

        AssertCpf(cpf, 0m, 0m, 0m);
    }
}
