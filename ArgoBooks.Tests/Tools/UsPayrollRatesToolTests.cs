using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates;
using ArgoBooks.UsPayrollRates.Local;
using Xunit;

namespace ArgoBooks.Tests.Tools;

/// <summary>The rate tool's commands, run on a copy of the repo's 2026-07 edition in a scratch repository.</summary>
public class UsPayrollRatesToolTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("argo-us-tool-").FullName;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public UsPayrollRatesToolTests()
    {
        File.WriteAllText(Path.Combine(_root, "ArgoBooks.sln"), string.Empty);
        Copy(Path.Combine(RepoRoot(), "tools", "ArgoBooks.UsPayrollRates", "Editions", "2026-07"), Edition("2026-07"));
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }

    private string Edition(string fileId) => Path.Combine(_root, "tools", "ArgoBooks.UsPayrollRates", "Editions", fileId);

    private string Embedded(string fileId) => Path.Combine(_root, "ArgoBooks.Core", "Resources", "Payroll", "Us", $"{fileId}.json.gz");

    private string Website => Path.Combine(_root, "website");

    private int Run(params string[] args) => Program.Run(args, _root, _output, _error);

    [Fact]
    public void BuildRefusesAnEditionFiledUnderAnotherHalfYear()
    {
        // The misfiled edition is copied in from the repo, since Windows may still be scanning the scratch copy and refuse to rename it.
        Copy(Path.Combine(RepoRoot(), "tools", "ArgoBooks.UsPayrollRates", "Editions", "2026-07"), Edition("2027-07"));

        Assert.Equal(1, Run("build", "2027-07"));
        Assert.Contains("US-2026-07", _error.ToString());
        Assert.False(File.Exists(Embedded("2027-07")));
    }

    [Fact]
    public void BuildNamesBothFilesItWrites()
    {
        Assert.Equal(0, Run("build", "2026-07", "--website", Website));

        Assert.Contains(Embedded("2026-07"), _output.ToString());
        Assert.Contains(Path.Combine(Website, "2026-07.json.gz"), _output.ToString());
    }

    [Fact]
    public void BuildRebuildsAnUnchangedWebsiteFileAtTheSameRevision()
    {
        Assert.Equal(0, Run("build", "2026-07", "--website", Website));
        Assert.Equal(0, Run("build", "2026-07", "--website", Website));
    }

    [Fact]
    public void BuildRefusesToChangeAWebsiteFileWithoutARisingRevision()
    {
        Assert.Equal(0, Run("build", "2026-07", "--website", Website));
        byte[] published = File.ReadAllBytes(Path.Combine(Website, "2026-07.json.gz"));
        Replace(Path.Combine(Edition("2026-07"), "local", "DE.json"), "\"Wilmington\"", "\"City of Wilmington\"");

        Assert.Equal(1, Run("build", "2026-07", "--website", Website));
        Assert.Contains("revision", _error.ToString());
        Assert.Equal(published, File.ReadAllBytes(Path.Combine(Website, "2026-07.json.gz")));

        string editionFile = Path.Combine(Edition("2026-07"), "edition.json");
        JsonNode edition = JsonNode.Parse(File.ReadAllText(editionFile))!;
        edition["revision"] = edition["revision"]!.GetValue<int>() + 1;
        File.WriteAllText(editionFile, edition.ToJsonString());
        Assert.Equal(0, Run("build", "2026-07", "--website", Website));
    }

    [Fact]
    public void RollMarksEveryStateAndLocalFileCarriedForwardAndKeepsTheirLayout()
    {
        Assert.Equal(0, Run("roll", "2026-07", "2027-01"));

        foreach (string folder in new[] { "states", "local" })
        {
            foreach (string file in Directory.GetFiles(Path.Combine(Edition("2027-01"), folder), "*.json"))
            {
                JsonNode rolled = JsonNode.Parse(File.ReadAllText(file))!;
                JsonNode original = JsonNode.Parse(File.ReadAllText(Path.Combine(Edition("2026-07"), folder, Path.GetFileName(file))))!;
                JsonObject[] entries = Entries(rolled);

                Assert.All(entries, e => Assert.True(e["carriedForward"]?.GetValue<bool>(), file));
                foreach (JsonObject entry in entries.Concat(Entries(original)))
                {
                    entry.Remove("carriedForward");
                }

                Assert.True(JsonNode.DeepEquals(original, rolled), file);
            }
        }

        Assert.Contains("\"reciprocity\": [ \"IN\", \"MD\", \"NJ\", \"OH\", \"VA\", \"WV\" ]",
            File.ReadAllText(Path.Combine(Edition("2027-01"), "states", "PA.json")));
    }

    [Fact]
    public void CheckNamesCarriedForwardLocalFilesAndLastYearsFigures()
    {
        Run("roll", "2026-07", "2027-01");

        Assert.Equal(0, Run("check", "2027-01"));

        string output = _output.ToString();
        Assert.Contains("carried forward local files: AL CO DE IN KY MD MI MO NY OH OR PA WV", output);
        Assert.Contains("Federal figures are for 2026", output);
        Assert.Contains("Deduction limits are for 2026", output);
    }

    [Fact]
    public void CheckListsTheAreasOnlyTheFullListReaches()
    {
        Assert.Equal(0, Run("check", "2026-07"));

        string line = _output.ToString().Split('\n').Single(l => l.StartsWith("areas only the full list reaches", StringComparison.Ordinal));
        Assert.Contains("OH-9001", line);
        Assert.Contains("OR-METRO", line);
        Assert.DoesNotContain("MD-UNKNOWN", line);
        Assert.DoesNotContain("OR-STT", line);
    }

    [Fact]
    public void AStateFieldTheModelLacksIsRefusedByBuildButIgnoredByTheApp()
    {
        Assert.Equal(0, Run("build", "2026-07"));
        byte[] built = File.ReadAllBytes(Embedded("2026-07"));
        JsonNode json = JsonNode.Parse(Unzip(built))!;
        json["states"]!["PA"]![0]!["laterField"] = true;
        UsPayrollRateTable? read = UsRateFile.Read(new MemoryStream(Zip(json.ToJsonString())));

        Assert.NotNull(read);
        Assert.Empty(UsPayrollRateValidator.Validate(read));

        Replace(Path.Combine(Edition("2026-07"), "states", "PA.json"), "\"state\": \"PA\",", "\"state\": \"PA\", \"laterField\": true,");
        Assert.Equal(1, Run("build", "2026-07"));
        Assert.Contains("laterField", _error.ToString());
    }

    [Fact]
    public void BuildRefusesAFormulaFieldTheStateDoesNotRead()
    {
        JsonNode pa = JsonNode.Parse(File.ReadAllText(Path.Combine(Edition("2026-07"), "states", "PA.json")))!;
        JsonNode entry = pa is JsonArray array ? array[0]! : pa;
        entry["withholding"]!["rat"] = 0.0307;
        File.WriteAllText(Path.Combine(Edition("2026-07"), "states", "PA.json"), pa.ToJsonString());

        Assert.Equal(1, Run("build", "2026-07"));
        Assert.Contains("'rat'", _error.ToString());
    }

    [Theory]
    [InlineData("2026-07", 2026)]
    [InlineData("2027-01", 2027)]
    [InlineData("2028-01", 2027)]
    [InlineData("2031-07", 2027)]
    public void MarylandKeepsItsLatestCountyRatesForALaterEdition(string fileId, int ratesYear) =>
        Assert.Equal(ratesYear, MDLocalBuilder.RatesYear(Edition(fileId)));

    private static string Unzip(byte[] bytes)
    {
        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return reader.ReadToEnd();
    }

    private static byte[] Zip(string json)
    {
        var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(Encoding.UTF8.GetBytes(json));
        }

        return output.ToArray();
    }

    private static JsonObject[] Entries(JsonNode root) =>
        root is JsonArray array ? array.Select(e => e!.AsObject()).ToArray() : [root.AsObject()];

    private static void Replace(string file, string from, string to)
    {
        string text = File.ReadAllText(file);
        Assert.Contains(from, text);
        File.WriteAllText(file, text.Replace(from, to));
    }

    private static void Copy(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        foreach (string dir in Directory.GetDirectories(source))
        {
            Copy(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository root was not found above the test assembly.");
    }
}
