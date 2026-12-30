using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Editions;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg.Rates;

/// <summary>The 2026 and 2027 editions as built from their source folders, and the validator's rules against copies of them with one thing broken.</summary>
public class SgPayrollRateValidatorTests
{
    private static readonly PayrollEditionFile<SgPayrollRateTable> EditionFile = new(SgRateJson.Options);

    public static TheoryData<string> Years() => new() { "2026", "2027" };

    [Theory]
    [MemberData(nameof(Years))]
    public void TheSourceEditionHasNoProblems(string year) =>
        Assert.Empty(SgPayrollRateValidator.Problems(Edition(year)));

    [Theory]
    [MemberData(nameof(Years))]
    public void TheBuiltInEditionIsWhatItsSourceFolderBuilds(string year)
    {
        byte[] embedded = EmbeddedBytes(year);

        Assert.True(Unzip(EditionFile.Write(Edition(year))) == Unzip(embedded), $"The built-in {year} edition differs from its source folder; run build {year}.");
        Assert.Empty(SgPayrollRateValidator.Problems(EditionFile.Read(new MemoryStream(embedded))!));
    }

    [Theory]
    [MemberData(nameof(Years))]
    public void TheEditionRunsForItsCalendarYear(string year)
    {
        SgPayrollRateTable table = Edition(year);
        int y = int.Parse(year, CultureInfo.InvariantCulture);

        Assert.Equal($"SG-{year}", table.EditionId);
        Assert.Equal(new DateTime(y, 1, 1), table.EffectiveFrom);
        Assert.Equal(new DateTime(y, 12, 31), table.EffectiveTo);
        Assert.Equal(SgPayrollRateTable.CurrentFormatVersion, table.FormatVersion);
        Assert.Contains(table.Sources, s => s.StartsWith("https://www.cpf.gov.sg/", StringComparison.Ordinal));
        Assert.Contains(table.Sources, s => s.StartsWith("https://www.mom.gov.sg/", StringComparison.Ordinal));
        Assert.Contains(table.Sources, s => s.StartsWith("https://www.iras.gov.sg/", StringComparison.Ordinal));
    }

    [Fact]
    public void The2026CpfFiguresAreCpfsTables()
    {
        SgCpfRates cpf = Edition("2026").Cpf;

        Assert.Equal((8000m, 102000m, 50m, 500m, 750m), (cpf.OwCeiling, cpf.AnnualCeiling, cpf.NoCpfUpTo, cpf.EmployeeShareFrom, cpf.FullRateFrom));
        Assert.Equal((1.5m, 5m, 14), (cpf.LateInterestMonthlyPercent, cpf.LateInterestMinimum, cpf.DueDayOfNextMonth));
        Assert.Equal(["1", "2", "3", "4", "5"], cpf.Tables.Select(t => t.Id));
        AssertBands(cpf, "1", ("55 and below", 0, 17, 20, 60), ("Above 55 to 60", 55, 16, 18, 54), ("Above 60 to 65", 60, 12.5m, 12.5m, 37.5m),
            ("Above 65 to 70", 65, 9, 7.5m, 22.5m), ("Above 70", 70, 7.5m, 5, 15));
        AssertBands(cpf, "2", ("55 and below", 0, 4, 5, 15), ("Above 55 to 60", 55, 4, 5, 15), ("Above 60 to 65", 60, 3.5m, 5, 15),
            ("Above 65", 65, 3.5m, 5, 15));
        AssertBands(cpf, "3", ("55 and below", 0, 9, 15, 45), ("Above 55 to 60", 55, 6, 12.5m, 37.5m), ("Above 60 to 65", 60, 3.5m, 7.5m, 22.5m),
            ("Above 65", 65, 3.5m, 5, 15));
        AssertBands(cpf, "4", ("55 and below", 0, 17, 5, 15), ("Above 55 to 60", 55, 16, 5, 15), ("Above 60 to 65", 60, 12.5m, 5, 15),
            ("Above 65 to 70", 65, 9, 5, 15), ("Above 70", 70, 7.5m, 5, 15));
        AssertBands(cpf, "5", ("55 and below", 0, 17, 15, 45), ("Above 55 to 60", 55, 16, 12.5m, 37.5m), ("Above 60 to 65", 60, 12.5m, 7.5m, 22.5m),
            ("Above 65 to 70", 65, 9, 5, 15), ("Above 70", 70, 7.5m, 5, 15));
    }

    [Fact]
    public void The2027EditionChangesOnlyTheSeniorRatesAndTheHolidays()
    {
        SgPayrollRateTable before = Edition("2026");
        SgPayrollRateTable after = Edition("2027");

        AssertBands(after.Cpf, "1", ("55 and below", 0, 17, 20, 60), ("Above 55 to 60", 55, 16.5m, 19, 57), ("Above 60 to 65", 60, 13, 13, 39),
            ("Above 65 to 70", 65, 9, 7.5m, 22.5m), ("Above 70", 70, 7.5m, 5, 15));
        Assert.Equal([17m, 16.5m, 13m, 9m, 7.5m], after.Cpf.Tables.Single(t => t.Id == "4").Bands.Select(b => b.Employer));
        Assert.Equal([17m, 16.5m, 13m, 9m, 7.5m], after.Cpf.Tables.Single(t => t.Id == "5").Bands.Select(b => b.Employer));

        // Everything but those rows and the holidays is carried over unchanged.
        foreach (string id in new[] { "1", "4", "5" })
        {
            foreach (int age in new[] { 55, 60 })
            {
                SgCpfBand old = before.Cpf.Tables.Single(t => t.Id == id).Bands.Single(b => b.AgeAbove == age);
                SgCpfBand now = after.Cpf.Tables.Single(t => t.Id == id).Bands.Single(b => b.AgeAbove == age);
                Assert.NotEqual(old.Employer, now.Employer);
                if (id != "1")
                {
                    Assert.Equal((old.Employee, old.PhaseIn), (now.Employee, now.PhaseIn));
                }

                (old.Employer, old.Employee, old.PhaseIn) = (now.Employer, now.Employee, now.PhaseIn);
            }
        }

        Assert.Equal(Json(before.Cpf), Json(after.Cpf));
        Assert.Equal(Json(before.Funds), Json(after.Funds));
        Assert.Equal(Json(before.Sdl), Json(after.Sdl));
        Assert.Equal(Json(before.EmploymentAct), Json(after.EmploymentAct));
        Assert.Equal(Json(before.Ir8a), Json(after.Ir8a));
        Assert.Equal(Json(before.Ir21), Json(after.Ir21));
    }

    [Fact]
    public void TheFundTablesAreTheFundsOwn()
    {
        SgFundRates funds = Edition("2026").Funds;

        Assert.Equal(50m, funds.MinimumWages);
        AssertFund(funds, SgFund.Cdac, "04", (2000, 0.5m), (3500, 1), (5000, 1.5m), (7500, 2), (null, 3));
        AssertFund(funds, SgFund.Ecf, "05", (1000, 2), (1500, 4), (2500, 6), (4000, 9), (7000, 12), (10000, 16), (null, 20));
        AssertFund(funds, SgFund.Mbmf, "02", (1000, 3), (2000, 4.5m), (3000, 6.5m), (4000, 15), (6000, 19.5m), (8000, 22), (10000, 24), (null, 26));
        AssertFund(funds, SgFund.Sinda, "03", (1000, 1), (1500, 3), (2500, 5), (4500, 7), (7500, 9), (10000, 12), (15000, 18), (null, 30));
        Assert.Equal(new (decimal, decimal)[] { (1.75m, 1.25m), (3m, 1.5m), (5m, 1.5m), (11m, 4m), (13.5m, 6m), (14.5m, 7.5m), (16m, 8m), (17.5m, 8.5m) },
            funds.Tables.Single(t => t.Fund == SgFund.Mbmf).Bands.Select(b => (b.MosqueAndEducation!.Value, b.Mendaki!.Value)));
    }

    [Fact]
    public void TheSdlEmploymentActAndIr21FiguresAreTheAgencies()
    {
        SgPayrollRateTable table = Edition("2026");

        Assert.Equal((0.25m, 4500m, 2m, 11.25m, "T16GB0003CSDF"), (table.Sdl.RatePercent, table.Sdl.WageCap, table.Sdl.Minimum, table.Sdl.Maximum, table.Sdl.PayNowUen));
        SgEmploymentActRates ea = table.EmploymentAct;
        Assert.Equal((4500m, 2600m, 13.60m, 1.5m, 44m, 72m), (ea.WorkmanBasicLimit, ea.NonWorkmanBasicLimit, ea.NonWorkmanHourlyCap, ea.OvertimeMultiplier, ea.HoursPerWeek, ea.MonthlyOvertimeLimit));
        Assert.Equal((7, 14), (ea.PayWithinDays, ea.OvertimePayWithinDays));
        Assert.Equal((25m, 25m, 25m, 50m), (ea.DamageLimitPercent, ea.AccommodationLimitPercent, ea.AdvanceLimitPercent, ea.TotalDeductionLimitPercent));
        Assert.Equal([7, 8, 9, 10, 11, 12, 13, 14], ea.AnnualLeaveDays);
        Assert.Equal((60, 21000m, 1, 10), (table.Ir21.ShortStayDays, table.Ir21.LowIncome, table.Ir21.NoticeMonths, table.Ir21.DirectivePayDays));
    }

    [Fact]
    public void TheIr8aRulesMatchIrassTemplate()
    {
        SgIr8aRules ir8a = Edition("2026").Ir8a;

        Assert.Equal("https://file.go.gov.sg/ir8a-import-template.xlsx", ir8a.TemplateUrl);
        Assert.Equal("version 1.0", ir8a.TemplateVersion);
        Assert.Equal(44, ir8a.Headers.Count);
        Assert.Equal("*Record No.", ir8a.Headers[0]);
        Assert.Equal("Bank salary is credited to [Choose option]", ir8a.Headers[13]);
        Assert.Equal(" Compensation for loss of office indicator <Indicator is automatically prefilled when applicable after record import to digital service>", ir8a.Headers[24]);
        Assert.Equal("d6) Excess / voluntary contribution to CPF by employer ", ir8a.Headers[29]);
        Assert.Equal("LIFE INSURANCE PREMIUMS deducted from salaries  ", ir8a.Headers[43]);
        Assert.Equal(163, ir8a.Banks.Count);
        foreach ((string name, string code) in new[] { ("DBS/POSB", "7171"), ("OCBC", "7339"), ("UOB", "7375"), ("MAYBANK SINGAPORE LIMITED", "7302"),
                     ("STANDARD CHARTERED BANK (SG)", "9496"), ("HSBC BANK (SINGAPORE) LIMITED", "9548"), ("GXS BANK PTE. LTD", "9751"), ("OTHERS", "1111") })
        {
            Assert.Equal(code, ir8a.Banks.Single(b => b.Name == name).Code);
        }

        Assert.Equal((5, 3, 1, 200), (ir8a.AisThreshold, ir8a.DueMonth, ir8a.DueDay, ir8a.MaxRecordsPerFile));
    }

    [Theory]
    [MemberData(nameof(Years))]
    public void TheHolidaysAreMomsDates(string year)
    {
        string[] expected = year == "2026"
            ? ["2026-01-01", "2026-02-17", "2026-02-18", "2026-03-21", "2026-04-03", "2026-05-01", "2026-05-27", "2026-05-31", "2026-08-09", "2026-11-08", "2026-12-25"]
            : ["2027-01-01", "2027-02-06", "2027-02-07", "2027-03-10", "2027-03-26", "2027-05-01", "2027-05-17", "2027-05-20", "2027-08-09", "2027-10-28", "2027-12-25"];

        List<SgPublicHoliday> holidays = Edition(year).Holidays;

        Assert.Equal(expected, holidays.Select(h => h.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        Assert.Equal(["New Year's Day", "Chinese New Year", "Chinese New Year", "Hari Raya Puasa", "Good Friday", "Labour Day", "Hari Raya Haji", "Vesak Day",
            "National Day", "Deepavali", "Christmas Day"], holidays.Select(h => h.Name));
    }

    [Fact]
    public void ATableMissingABandIsOneProblem()
    {
        SgPayrollRateTable table = Edition("2026");
        table.Cpf.Tables.Single(t => t.Id == "1").Bands.RemoveAll(b => b.AgeAbove == 60);

        Assert.Contains("above 60", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void OverlappingBandsAreOneProblem()
    {
        SgPayrollRateTable table = Edition("2026");
        List<SgCpfBand> bands = table.Cpf.Tables.Single(t => t.Id == "3").Bands;
        SgCpfBand copy = bands[1];
        bands.Insert(2, new SgCpfBand { Label = copy.Label, AgeAbove = copy.AgeAbove, Employer = copy.Employer, Employee = copy.Employee, PhaseIn = copy.PhaseIn });

        Assert.Contains("overlap", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void BandsOutOfAgeOrderAreOneProblem()
    {
        SgPayrollRateTable table = Edition("2026");
        List<SgCpfBand> bands = table.Cpf.Tables.Single(t => t.Id == "5").Bands;
        (bands[3], bands[4]) = (bands[4], bands[3]);

        Assert.Contains("rise in age", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void ARateAbove100PercentIsOneProblem()
    {
        SgPayrollRateTable table = Edition("2026");
        table.Cpf.Tables.Single(t => t.Id == "1").Bands[0].Employer = 170;

        Assert.Contains("percents", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void APhaseInThatMissesTheFullRateIsOneProblem()
    {
        SgPayrollRateTable table = Edition("2027");
        table.Cpf.Tables.Single(t => t.Id == "1").Bands[2].PhaseIn = 37.5m;

        Assert.Contains("it must be 39", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AFundBandOutOfOrderIsOneProblem()
    {
        SgPayrollRateTable table = Edition("2026");
        List<SgFundBand> bands = table.Funds.Tables.Single(t => t.Fund == SgFund.Cdac).Bands;
        (bands[1].UpTo, bands[2].UpTo) = (bands[2].UpTo, bands[1].UpTo);

        Assert.Contains("must rise", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AFundWithoutAnOpenLastBandIsOneProblem()
    {
        SgPayrollRateTable table = Edition("2026");
        table.Funds.Tables.Single(t => t.Fund == SgFund.Sinda).Bands[^1].UpTo = 20000;

        Assert.Contains("open", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void MbmfPartsThatDontAddUpAreOneProblem()
    {
        SgPayrollRateTable table = Edition("2026");
        table.Funds.Tables.Single(t => t.Fund == SgFund.Mbmf).Bands[3].Mendaki = 3.5m;

        Assert.Contains("mendaki", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AMissingFundIsOneProblem()
    {
        SgPayrollRateTable table = Edition("2026");
        table.Funds.Tables.RemoveAll(t => t.Fund == SgFund.Ecf);

        Assert.Contains("ECF", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void FortyThreeHeadersAreOneProblem()
    {
        SgPayrollRateTable table = Edition("2026");
        table.Ir8a.Headers.RemoveAt(43);

        Assert.Contains("43 headers", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Theory]
    [InlineData("http://file.go.gov.sg/ir8a-import-template.xlsx")]
    [InlineData("https://file.go.gov.sg.example.com/ir8a-import-template.xlsx")]
    [InlineData("https://example.com/ir8a-import-template.xlsx")]
    [InlineData("")]
    public void ATemplateOffGovSgIsOneProblem(string url)
    {
        SgPayrollRateTable table = Edition("2026");
        table.Ir8a.TemplateUrl = url;

        Assert.Contains("gov.sg", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AHolidayOutsideTheEditionsYearIsOneProblem()
    {
        SgPayrollRateTable table = Edition("2027");
        table.Holidays.Add(new SgPublicHoliday { Date = new DateTime(2028, 1, 1), Name = "New Year's Day" });

        Assert.Contains("outside SG-2027", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AnEditionThatDoesntRunForItsYearIsOneProblem()
    {
        SgPayrollRateTable table = Edition("2026");
        table.EffectiveTo = new DateTime(2027, 12, 31);

        Assert.Contains("31 December 2026", Assert.Single(SgPayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void DroppedFindsARemovedFund()
    {
        SgPayrollRateTable held = Edition("2026");
        SgPayrollRateTable revision = Edition("2026");
        revision.Funds.Tables.RemoveAll(t => t.Fund == SgFund.Mbmf);

        Assert.Equal(["fund mbmf"], SgPayrollRateValidator.Dropped(held, revision));
    }

    [Fact]
    public void DroppedFindsARemovedTableAndBand()
    {
        SgPayrollRateTable held = Edition("2026");
        SgPayrollRateTable revision = Edition("2026");
        revision.Cpf.Tables.RemoveAll(t => t.Id == "2");
        revision.Cpf.Tables.Single(t => t.Id == "1").Bands.RemoveAll(b => b.AgeAbove == 70);

        Assert.Equal(["cpf table 1 band Above 70", "cpf table 2"], SgPayrollRateValidator.Dropped(held, revision));
    }

    [Fact]
    public void DroppedIsEmptyWhenARevisionKeepsEverything()
    {
        SgPayrollRateTable revision = Edition("2026");
        revision.Revision = 2;
        revision.Cpf.Tables.Single(t => t.Id == "1").Bands[0].Employer = 17.5m;

        Assert.Empty(SgPayrollRateValidator.Dropped(Edition("2026"), revision));
    }

    private static void AssertBands(SgCpfRates cpf, string id, params (string Label, int AgeAbove, decimal Employer, decimal Employee, decimal PhaseIn)[] expected) =>
        Assert.Equal(expected, cpf.Tables.Single(t => t.Id == id).Bands.Select(b => (b.Label, b.AgeAbove, b.Employer, b.Employee, b.PhaseIn)));

    private static void AssertFund(SgFundRates funds, SgFund fund, string paymentCode, params (int? UpTo, decimal Amount)[] expected)
    {
        SgFundTable table = funds.Tables.Single(t => t.Fund == fund);
        Assert.Equal(paymentCode, table.PaymentCode);
        Assert.Equal(expected.Select(e => ((decimal?)e.UpTo, e.Amount)), table.Bands.Select(b => (b.UpTo, b.Amount)));
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, SgRateJson.Options);

    private static SgPayrollRateTable Edition(string year) => SgEditionAssembler.Assemble(Path.Combine(EditionsFolder(), year));

    private static byte[] EmbeddedBytes(string year)
    {
        Assembly core = typeof(SgPayrollRateTable).Assembly;
        string name = core.GetManifestResourceNames().SingleOrDefault(n => n == $"ArgoBooks.Core.Resources.Payroll.Sg.{year}.json.gz")
                      ?? throw new Xunit.Sdk.XunitException($"No built-in edition for {year}; run build {year}.");
        using Stream stream = core.GetManifestResourceStream(name)!;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static string Unzip(byte[] bytes)
    {
        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return reader.ReadToEnd();
    }

    private static string EditionsFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string editions = Path.Combine(dir.FullName, "tools", "ArgoBooks.SgPayrollRates", "Editions");
            if (Directory.Exists(editions))
            {
                return editions;
            }
        }

        throw new DirectoryNotFoundException("The Singapore rate editions folder was not found above the test assembly.");
    }
}
