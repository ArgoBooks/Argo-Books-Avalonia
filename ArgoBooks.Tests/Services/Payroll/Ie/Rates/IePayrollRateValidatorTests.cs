using System.IO.Compression;
using System.Reflection;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Rates;

/// <summary>The 2027 edition as built from its source folder, the validator's rules against copies of it with one thing broken, and the assembler's refusals.</summary>
public class IePayrollRateValidatorTests : IDisposable
{
    private readonly List<string> _copies = [];

    public void Dispose()
    {
        foreach (string folder in _copies.Where(Directory.Exists))
        {
            Directory.Delete(folder, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void TheSourceEditionHasNoProblems() =>
        Assert.Empty(IePayrollRateValidator.Problems(Edition()));

    [Fact]
    public void TheBuiltInEditionIsWhatItsSourceFolderBuilds()
    {
        byte[] embedded = EmbeddedBytes("2027");

        Assert.True(Unzip(IeRateFile.Write(Edition())) == Unzip(embedded), "The built-in 2027 edition differs from its source folder; run build 2027.");
        Assert.Empty(IePayrollRateValidator.Problems(IeRateFile.Read(new MemoryStream(embedded))!));
    }

    [Fact]
    public void TheEditionRunsForItsCalendarYear()
    {
        IePayrollRateTable table = Edition();

        Assert.Equal(("IE-2027", 1, IePayrollRateTable.CurrentFormatVersion), (table.EditionId, table.Revision, table.FormatVersion));
        Assert.Equal(new DateTime(2027, 1, 1), table.EffectiveFrom);
        Assert.Equal(new DateTime(2027, 12, 31), table.EffectiveTo);
        Assert.Equal(new DateTime(2026, 12, 31), table.CheckedOn);
    }

    [Fact]
    public void EverySectionNamesOfficialSourcesCheckedOnTheEditionsDay()
    {
        IePayrollRateTable table = Edition();
        List<IeSource>[] sections =
        [
            table.Sources, table.IncomeTax.Sources, table.Usc.Sources, table.Prsi.Sources, table.MyFutureFund.Sources, table.Benefits.Sources,
            table.Pensions.Sources, table.Wages.Sources, table.HolidaySources, table.Deadlines.Sources,
        ];
        string[] official = ["www.revenue.ie", "data.oireachtas.ie", "president.ie", "assets.gov.ie", "www.gov.ie", "www.irishstatutebook.ie", "www.citizensinformation.ie", "pensionsauthority.ie"];

        Assert.All(sections, list => Assert.NotEmpty(list));
        Assert.All(sections.SelectMany(s => s), source =>
        {
            Assert.Contains(new Uri(source.Url).Host, official);
            Assert.Equal(Uri.UriSchemeHttps, new Uri(source.Url).Scheme);
            Assert.False(string.IsNullOrWhiteSpace(source.Covers));
            Assert.Equal(table.CheckedOn, source.Checked);
        });
    }

    // Revenue's Employers' Guide (9.5.2, page 65): four fortnightly and two four-weekly pay days get the cut-off.
    [Fact]
    public void EmergencyTaxPeriodsAreTheEmployersGuides()
    {
        IeIncomeTaxRates tax = Edition().IncomeTax;

        Assert.Equal([4, 4, 2, 1], Enum.GetValues<IeRateFrequency>().Select(tax.EmergencyPeriodsWithCutOff));
        Assert.Equal((20m, 40m, 46_500m, IePeriodRounding.Up), (tax.StandardRatePercent, tax.HigherRatePercent, tax.SinglePersonCutOff, tax.PeriodRounding));
    }

    [Fact]
    public void TheEmployerStepIsAt600AWeekBeforeAndAfterOctober()
    {
        IePrsiRates prsi = Edition().Prsi;
        IePrsiFrequencyRates weekly = prsi.For(IeRateFrequency.Weekly)!;

        Assert.Equal(600m, weekly.EmployerStep);
        Assert.Equal((54.90m, 68.40m), (Math.Round(600m * prsi.RatePeriods[0].ClassAEmployerLowPercent / 100m, 2), Math.Round(600.01m * prsi.RatePeriods[0].ClassAEmployerHighPercent / 100m, 2)));
        Assert.Equal((55.80m, 69.30m), (Math.Round(600m * prsi.RatePeriods[1].ClassAEmployerLowPercent / 100m, 2), Math.Round(600.01m * prsi.RatePeriods[1].ClassAEmployerHighPercent / 100m, 2)));
    }

    [Fact]
    public void ARatePeriodGapIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Prsi.RatePeriods[1].From = new DateTime(2027, 10, 2);

        Assert.Contains("gap or an overlap", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void ARatePeriodOverlapIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Prsi.RatePeriods[0].To = new DateTime(2027, 10, 1);

        Assert.Contains("gap or an overlap", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void RatePeriodsThatStopShortOfTheYearEndAreOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Prsi.RatePeriods[1].To = new DateTime(2027, 12, 30);

        Assert.Contains("must run from 2027-01-01 to 2027-12-31", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void ARepeatedRatePeriodIdIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Prsi.RatePeriods[1].Id = "2027-01";

        Assert.Contains("id no other period has", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AUscBandThatDoesntRiseIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Usc.Bands[2].UpTo = 30_000m;

        Assert.Contains("must rise", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AUscBandListWithoutAnOpenLastBandIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Usc.ReducedBands[^1].UpTo = 100_000m;

        Assert.Contains("only the last band is open", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void APrsiBandGapIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Prsi.For(IeRateFrequency.Monthly)!.ClassA.Single(b => b.Subclass == "A1").From = 2_600.02m;

        Assert.Contains("Monthly Class A must rise without a gap", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void ACreditThatDoesntRunOutAtTheTopOfAxIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Prsi.For(IeRateFrequency.Fortnightly)!.Credit.Maximum = 25m;

        Assert.Contains("Fortnightly credit of 25", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AMissingFrequencyIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Prsi.Frequencies.RemoveAll(f => f.Frequency == IeRateFrequency.FourWeekly);

        Assert.Contains("FourWeekly once, not 0 times", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AMissingEmergencyFrequencyIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.IncomeTax.Emergency.RemoveAll(e => e.Frequency == IeRateFrequency.Fortnightly);

        Assert.Contains("emergency must list Fortnightly once", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AMissingCarCategoryIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Benefits.Car.Categories.RemoveAll(c => c.Category == "B");

        Assert.Contains("category B once", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AYouthRateThatIsntItsShareOfTheAdultRateIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Wages.MinimumWage.Single(b => b.FromAge == 19).Hourly = 13.46m;

        Assert.Contains("is 13.45, not 13.46", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AHolidayOutsideTheEditionsYearIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Holidays.Add(new IePublicHoliday { Date = new DateTime(2028, 1, 1), Name = "New Year's Day" });

        Assert.Contains("outside IE-2027", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void AnEditionThatDoesntRunForItsYearIsAProblem()
    {
        IePayrollRateTable table = Edition();
        table.EffectiveTo = new DateTime(2028, 12, 31);

        Assert.Contains("IE-2027 must run from 1 January 2027 to 31 December 2027.", IePayrollRateValidator.Problems(table));
    }

    [Theory]
    [InlineData("IE-27")]
    [InlineData("SG-2027")]
    [InlineData("IE-2027-01")]
    public void AnIdNotShapedLikeIe2027IsOneProblem(string id)
    {
        IePayrollRateTable table = Edition();
        table.EditionId = id;

        Assert.Contains("must look like IE-2027", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void ASourceThatIsNotAWebAddressIsOneProblem()
    {
        IePayrollRateTable table = Edition();
        table.Deadlines.Sources[0].Url = "Employers' Guide 18.5";

        Assert.Contains("deadlines.json source", Assert.Single(IePayrollRateValidator.Problems(table)));
    }

    [Fact]
    public void ASectionMissingFromADownloadShowsAsAMissingFile()
    {
        IePayrollRateTable table = Edition();
        table.Pensions = new IePensionRates();

        Assert.Contains("pensions.json names no sources, or is missing.", IePayrollRateValidator.Problems(table));
    }

    [Fact]
    public void AnEmptyEditionHasProblemsWithoutThrowing()
    {
        Assert.NotEmpty(IePayrollRateValidator.Problems(new IePayrollRateTable()));
    }

    [Fact]
    public void DroppedFindsARemovedRatePeriod()
    {
        IePayrollRateTable revision = Edition();
        revision.Prsi.RatePeriods.RemoveAt(1);

        Assert.Equal(["prsi rate period 2027-10"], IePayrollRateValidator.Dropped(Edition(), revision));
    }

    [Fact]
    public void DroppedFindsARemovedSubclassAndFrequency()
    {
        IePayrollRateTable revision = Edition();
        revision.Prsi.Frequencies.RemoveAll(f => f.Frequency == IeRateFrequency.Fortnightly);
        revision.Prsi.For(IeRateFrequency.Weekly)!.ClassS.RemoveAll(b => b.Subclass == "S1");

        Assert.Equal(["prsi Weekly S1", "prsi Fortnightly"], IePayrollRateValidator.Dropped(Edition(), revision));
    }

    [Fact]
    public void DroppedIsEmptyWhenARevisionKeepsEverything()
    {
        IePayrollRateTable revision = Edition();
        revision.Revision = 2;
        revision.Prsi.RatePeriods[1].ClassJEmployerPercent = 0.90m;

        Assert.Empty(IePayrollRateValidator.Dropped(Edition(), revision));
    }

    [Fact]
    public void TheAssemblerNamesAMissingFile()
    {
        string folder = CopyOfEdition();
        File.Delete(Path.Combine(folder, "wages.json"));

        var ex = Assert.Throws<InvalidDataException>(() => IeEditionAssembler.Assemble(folder));

        Assert.Contains("wages.json", ex.Message);
    }

    [Fact]
    public void TheAssemblerRefusesAMisspeltField()
    {
        string folder = CopyOfEdition();
        string file = Path.Combine(folder, "deadlines.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"returnDay\"", "\"returnDays\"", StringComparison.Ordinal));

        var ex = Assert.Throws<InvalidDataException>(() => IeEditionAssembler.Assemble(folder));

        Assert.Contains("deadlines.json", ex.Message);
    }

    [Fact]
    public void TheAssemblerRefusesAFileWithoutSources()
    {
        string folder = CopyOfEdition();
        File.WriteAllText(Path.Combine(folder, "pensions.json"), """{ "sources": [], "earningsCap": 115000 }""");

        var ex = Assert.Throws<InvalidDataException>(() => IeEditionAssembler.Assemble(folder));

        Assert.Contains("pensions.json must list its sources", ex.Message);
    }

    [Fact]
    public void TheAssemblerReadsEverySectionFile()
    {
        Assert.Equal(9, IeEditionAssembler.SectionFiles.Count);
        Assert.Equal(
            IeEditionAssembler.SectionFiles.Append("edition.json").Order(),
            Directory.GetFiles(Path.Combine(EditionsFolder(), "2027")).Select(f => Path.GetFileName(f)).Order());
    }

    internal static IePayrollRateTable Edition() => IeEditionAssembler.Assemble(Path.Combine(EditionsFolder(), "2027"));

    private string CopyOfEdition()
    {
        string folder = Path.Combine(Path.GetTempPath(), "argo-ie-edition-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        _copies.Add(folder);
        foreach (string file in Directory.GetFiles(Path.Combine(EditionsFolder(), "2027")))
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        }

        return folder;
    }

    private static byte[] EmbeddedBytes(string year)
    {
        Assembly core = typeof(IePayrollRateTable).Assembly;
        string name = core.GetManifestResourceNames().SingleOrDefault(n => n == $"ArgoBooks.Core.Resources.Payroll.Ie.{year}.json.gz")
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
            string editions = Path.Combine(dir.FullName, "tools", "ArgoBooks.IePayrollRates", "Editions");
            if (Directory.Exists(editions))
            {
                return editions;
            }
        }

        throw new DirectoryNotFoundException("The Irish rate editions folder was not found above the test assembly.");
    }
}
