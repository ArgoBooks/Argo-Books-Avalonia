using System.IO.Compression;
using System.Reflection;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Rates;

/// <summary>The editions built into the app against the source folders they are built from, since the app trusts them without a check.</summary>
public class UsEmbeddedEditionTests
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
        UsPayrollRateTable built = UsEditionAssembler.Assemble(Path.Combine(EditionsFolder(), fileId));

        Assert.True(Unzip(UsRateFile.Write(built)) == Unzip(embedded), $"The built-in {fileId} edition differs from its source folder; run build {fileId}.");
        Assert.Empty(UsPayrollRateValidator.Validate(UsRateFile.Read(new MemoryStream(embedded))));
    }

    private static byte[] EmbeddedBytes(string fileId)
    {
        Assembly core = typeof(UsPayrollRateService).Assembly;
        string name = core.GetManifestResourceNames().SingleOrDefault(n => n.StartsWith(UsPayrollRateService.ResourcePrefix, StringComparison.Ordinal)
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
            string editions = Path.Combine(dir.FullName, "tools", "ArgoBooks.UsPayrollRates", "Editions");
            if (Directory.Exists(editions))
            {
                return editions;
            }
        }

        throw new DirectoryNotFoundException("The rate editions folder was not found above the test assembly.");
    }
}
