using System.IO.Compression;
using System.Reflection;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za.Rates;

/// <summary>The figures the built-in editions give, read the way the app reads them.</summary>
public class ZaEditionValuesTests
{
    private static ZaPayrollRateTable For(int year, int month, int day) =>
        ZaPayrollRateService.Shared.GetForDate(new DateTime(year, month, day))
        ?? throw new Xunit.Sdk.XunitException($"No edition covers {year}-{month:D2}-{day:D2}.");

    [Fact]
    public void ChristmasEve2026UsesThe2027IncomeTaxFigures()
    {
        ZaPayrollRateTable table = For(2026, 12, 24);
        ZaIncomeTaxRates tax = table.IncomeTax;

        Assert.Equal("ZA-2027", table.EditionId);
        Assert.Equal(
            new[] { (0m, 0m, 0.18m), (245100m, 44118m, 0.26m), (383100m, 79998m, 0.31m), (530200m, 125599m, 0.36m), (695800m, 185215m, 0.39m), (887000m, 259783m, 0.41m), (1878600m, 666339m, 0.45m) },
            tax.Brackets.Select(b => (b.From, b.Base, b.Rate)).ToArray());
        Assert.Equal((17820m, 9765m, 3249m), (tax.Rebates.Primary, tax.Rebates.Secondary, tax.Rebates.Tertiary));
        Assert.Equal((99000m, 153250m, 171300m), (tax.Thresholds.Under65, tax.Thresholds.From65, tax.Thresholds.From75));
        Assert.Equal((376m, 376m, 254m), (tax.MedicalCredit.Main, tax.MedicalCredit.FirstDependant, tax.MedicalCredit.Additional));
        Assert.Equal(430000m, tax.RetirementCap);
    }

    [Fact]
    public void ChristmasEve2026UsesThe2027ContributionsAndAllowances()
    {
        ZaPayrollRateTable table = For(2026, 12, 24);

        Assert.Equal(17712m, table.Uif.MonthlyCeiling.At(new DateTime(2026, 12, 24)));
        Assert.Equal(4.95m, table.Allowances.KilometreRate);
        Assert.Equal(0.0825m, table.FringeBenefits.OfficialRates.At(new DateTime(2026, 10, 31)));
        Assert.Equal(0.08m, table.FringeBenefits.OfficialRates.At(new DateTime(2026, 7, 31)));
        Assert.Equal(30.23m, table.MinimumWage.National.At(new DateTime(2026, 12, 31)));
        Assert.Equal(668000m, table.Coida.MaximumEarnings);
    }

    [Fact]
    public void TheEtiTableOnNewYearsEveHasTheR1500Band()
    {
        ZaEtiBand band = For(2026, 12, 24).Eti.TableAt(new DateTime(2026, 12, 31)).BandFor(4000m);

        Assert.Equal((2500m, 5500m), (band.From, band.To));
        Assert.Equal(1500m, band.FirstYear.Of(4000m));
    }

    [Fact]
    public void The2027HolidaysIncludeChristmasNewYearAndWomensDayObserved()
    {
        IReadOnlyCollection<DateTime> holidays = For(2026, 12, 24).HolidayDates;

        Assert.Contains(new DateTime(2026, 12, 25), holidays);
        Assert.Contains(new DateTime(2026, 12, 26), holidays);
        Assert.Contains(new DateTime(2027, 1, 1), holidays);
        Assert.Contains(new DateTime(2026, 8, 10), holidays);
    }

    [Fact]
    public void MidYear2025UsesThe2026Figures()
    {
        ZaPayrollRateTable table = For(2025, 6, 30);
        ZaIncomeTaxRates tax = table.IncomeTax;

        Assert.Equal("ZA-2026", table.EditionId);
        Assert.Equal((17235m, 9444m, 3145m), (tax.Rebates.Primary, tax.Rebates.Secondary, tax.Rebates.Tertiary));
        Assert.Equal((364m, 364m, 246m), (tax.MedicalCredit.Main, tax.MedicalCredit.FirstDependant, tax.MedicalCredit.Additional));
        Assert.Equal(350000m, tax.RetirementCap);
    }

    [Fact]
    public void TheFirstOfMarch2027UsesTheCarriedForward2028Edition()
    {
        ZaPayrollRateTable table = For(2027, 3, 1);

        Assert.Equal("ZA-2028", table.EditionId);
        Assert.True(table.CarriedForward);
        Assert.Equal(0, table.Revision);
    }

    [Fact]
    public void NoEditionCoversTheDayBeforeThe2026TaxYear()
    {
        Assert.Null(ZaPayrollRateService.Shared.GetForDate(new DateTime(2025, 2, 28)));
    }

    [Fact]
    public void AFigureWithNoValueInForceIsRefused()
    {
        ZaPayrollRateTable table = For(2025, 6, 30);

        Assert.Throws<ZaPayrollNotSupportedException>(() => table.Bcea.EarningsThreshold.At(new DateTime(2025, 3, 31)));
        Assert.Equal(261748.45m, table.Bcea.EarningsThreshold.At(new DateTime(2025, 4, 1)));
    }

    public static TheoryData<string> SourceFolders()
    {
        var folders = new TheoryData<string>();
        foreach (string folder in Directory.GetDirectories(EditionsFolder()).Order(StringComparer.Ordinal))
        {
            folders.Add(Path.GetFileName(folder));
        }

        return folders;
    }

    [Theory]
    [MemberData(nameof(SourceFolders))]
    public void TheBuiltInEditionIsWhatItsSourceFolderBuilds(string year)
    {
        ZaPayrollRateTable built = ZaEditionAssembler.Assemble(Path.Combine(EditionsFolder(), year));

        Assert.True(Unzip(ZaRateFile.Write(built)) == Unzip(EmbeddedBytes(year)), $"The built-in {year} edition differs from its source folder; run build {year}.");
    }

    private static byte[] EmbeddedBytes(string year)
    {
        Assembly core = typeof(ZaPayrollRateService).Assembly;
        string name = core.GetManifestResourceNames().SingleOrDefault(n => n == ZaPayrollRateService.EmbeddedPrefix + year + ".json.gz")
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
            string editions = Path.Combine(dir.FullName, "tools", "ArgoBooks.ZaPayrollRates", "Editions");
            if (Directory.Exists(editions))
            {
                return editions;
            }
        }

        throw new DirectoryNotFoundException("The South African rate editions folder was not found above the test assembly.");
    }
}
