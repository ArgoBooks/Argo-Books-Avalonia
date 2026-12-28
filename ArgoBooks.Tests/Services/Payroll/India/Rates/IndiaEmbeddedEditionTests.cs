using System.IO.Compression;
using System.Reflection;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India.Rates;

/// <summary>The editions built into the app against the source folders they are built from, since the app trusts them without a check.</summary>
public class IndiaEmbeddedEditionTests
{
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
    public void TheBuiltInEditionIsWhatItsSourceFolderBuilds(string fileId)
    {
        byte[] embedded = EmbeddedBytes(fileId);
        IndiaPayrollRateTable built = IndiaEditionAssembler.Assemble(Path.Combine(EditionsFolder(), fileId));

        Assert.True(Unzip(IndiaRateFile.Write(built)) == Unzip(embedded), $"The built-in {fileId} edition differs from its source folder; run build {fileId}.");
        Assert.Empty(IndiaPayrollRateValidator.Validate(IndiaRateFile.Read(new MemoryStream(embedded))!));
    }

    [Fact]
    public void TheFirstEditionIsTheSampleCompanysTaxYear()
    {
        IndiaPayrollRateTable table = IndiaRateFile.Read(new MemoryStream(EmbeddedBytes("2026-27")))!;

        Assert.Equal("IN-2026-27", table.EditionId);
        Assert.Equal(new DateTime(2026, 4, 1), table.EffectiveFrom);
        Assert.Equal(new DateTime(2027, 3, 31), table.EffectiveTo);
    }

    private static byte[] EmbeddedBytes(string fileId)
    {
        Assembly core = typeof(IndiaPayrollRateService).Assembly;
        string name = core.GetManifestResourceNames().SingleOrDefault(n => n.StartsWith(IndiaPayrollRateService.ResourcePrefix, StringComparison.Ordinal)
                                                                           && n.EndsWith(fileId + ".json.gz", StringComparison.Ordinal))
                      ?? throw new Xunit.Sdk.XunitException($"No built-in edition for {fileId}; run build {fileId}.");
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
            string editions = Path.Combine(dir.FullName, "tools", "ArgoBooks.IndiaPayrollRates", "Editions");
            if (Directory.Exists(editions))
            {
                return editions;
            }
        }

        throw new DirectoryNotFoundException("The India rate editions folder was not found above the test assembly.");
    }
}
