using System.Text.Json;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.SalesTaxRulesTool;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Tools;

/// <summary>The sales tax rules tool's commands, run on the repo's country folders and on a scratch repository.</summary>
public class SalesTaxRulesToolTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("argo-sales-tax-tool-").FullName;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public SalesTaxRulesToolTests()
    {
        File.WriteAllText(Path.Combine(_root, "ArgoBooks.sln"), string.Empty);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }

    private string Website => Path.Combine(_root, "website");

    private int Run(params string[] args) => Program.Run(args, _root, _output, _error);

    private string WriteCountry(SalesTaxRules rules)
    {
        string folder = Path.Combine(_root, "tools", "ArgoBooks.SalesTaxRules", "Countries", rules.Country);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "rules.json");
        File.WriteAllText(path, JsonSerializer.Serialize(rules, SalesTaxRulesFile.Options));
        return path;
    }

    // The fixture under a real code, since the tool checks real codes only; ids carry the country's prefix.
    private static SalesTaxRules France()
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");
        zz.Country = "FR";
        zz.MemberOf = null;
        string json = JsonSerializer.Serialize(zz, SalesTaxRulesFile.Options).Replace("zz-", "fr-");
        return JsonSerializer.Deserialize<SalesTaxRules>(json, SalesTaxRulesFile.Options)!;
    }

    [Fact]
    public void Tool_BuildRefusesSameRevisionWithDifferentContent()
    {
        SalesTaxRules rules = France();
        string path = WriteCountry(rules);
        Assert.True(Run("build", "FR", "--website", Website) == 0, _error.ToString());
        byte[] published = File.ReadAllBytes(Path.Combine(Website, "FR.json.gz"));

        rules.Name = "France, changed";
        File.WriteAllText(path, JsonSerializer.Serialize(rules, SalesTaxRulesFile.Options));
        Assert.Equal(1, Run("build", "FR", "--website", Website));
        Assert.Contains("revision", _error.ToString());
        Assert.Equal(published, File.ReadAllBytes(Path.Combine(Website, "FR.json.gz")));

        rules.Revision++;
        File.WriteAllText(path, JsonSerializer.Serialize(rules, SalesTaxRulesFile.Options));
        Assert.True(Run("build", "FR", "--website", Website) == 0, _error.ToString());
    }

    [Fact]
    public void Tool_BuildAllWritesTheIndexBesideTheWebsiteFiles()
    {
        WriteCountry(France());
        Assert.True(Run("build", "all", "--website", Website) == 0, _error.ToString());

        Assert.True(File.Exists(Path.Combine(_root, "ArgoBooks.Core", "Resources", "SalesTax", "FR.json.gz")));
        using JsonDocument index = JsonDocument.Parse(File.ReadAllText(Path.Combine(Website, "index.json")));
        Assert.Equal("FR", index.RootElement.GetProperty("countries")[0].GetProperty("code").GetString());
    }

    [Fact]
    public void Tool_BuildRemovesFilesOfADroppedCountry()
    {
        SalesTaxRules rules = France();
        string path = WriteCountry(rules);
        Assert.True(Run("build", "all", "--website", Website) == 0, _error.ToString());
        string embedded = Path.Combine(_root, "ArgoBooks.Core", "Resources", "SalesTax", "FR.json.gz");
        Assert.True(File.Exists(embedded));

        File.WriteAllText(path, """{ "country": "FR", "name": "France", "dropped": true, "reason": "Not kept up" }""");
        Assert.True(Run("build", "all", "--website", Website) == 0, _error.ToString());

        Assert.False(File.Exists(embedded));
        Assert.False(File.Exists(Path.Combine(Website, "FR.json.gz")));
        Assert.Contains("FR dropped: Not kept up", _output.ToString());
        using JsonDocument index = JsonDocument.Parse(File.ReadAllText(Path.Combine(Website, "index.json")));
        Assert.Equal("FR", index.RootElement.GetProperty("dropped")[0].GetProperty("code").GetString());
    }

    [Fact]
    public void Tool_BuildRefusesAFolderNamedForAnotherCountry()
    {
        string path = WriteCountry(France());
        string moved = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path))!, "DE");
        Directory.Move(Path.GetDirectoryName(path)!, moved);

        Assert.Equal(1, Run("build", "DE"));
        Assert.Contains("DE", _error.ToString());
        Assert.Contains("FR", _error.ToString());
    }

    [Fact]
    public void Tool_BuildReportsValidationProblems()
    {
        SalesTaxRules rules = France();
        rules.Currency = "";
        WriteCountry(rules);

        Assert.Equal(1, Run("build", "FR"));
        Assert.NotEqual(string.Empty, _error.ToString());
        Assert.False(File.Exists(Path.Combine(_root, "ArgoBooks.Core", "Resources", "SalesTax", "FR.json.gz")));
    }

    [Fact]
    public void Tool_CheckAndBuildPrintAFirstRateWarningWithoutFailing()
    {
        SalesTaxRules rules = France();
        rules.Parts[0].Rates[0].From = new DateTime(2026, 6, 1);
        WriteCountry(rules);

        Assert.Equal(0, Run("check", "FR"));
        Assert.Contains("validation: passed", _output.ToString());
        Assert.Contains("warning: ", _output.ToString());
        Assert.Contains("2026-06-01", _output.ToString());

        Assert.True(Run("build", "FR") == 0, _error.ToString());
        Assert.True(File.Exists(Path.Combine(_root, "ArgoBooks.Core", "Resources", "SalesTax", "FR.json.gz")));
        Assert.Equal(2, _output.ToString().Split("warning: ").Length - 1);
    }

    [Fact]
    public void Tool_CheckListsAllSeventyOneFolders()
    {
        var output = new StringWriter();

        Assert.Equal(0, Program.Run(["check", "all"], RepoRoot(), output, _error));

        string[] lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(71, lines.Length);
        string[] expected =
        [
            "AE", "AR", "AT", "AU", "BD", "BE", "BG", "BR", "BW", "CA", "CH", "CL", "CN", "CO", "CY", "CZ", "DE", "DK", "EE",
            "ES", "EU", "FI", "FR", "GB", "GH", "GR", "HR", "HU", "ID", "IE", "IL", "IN", "IS", "IT", "JM", "JP", "KE", "KR",
            "LK", "LT", "LU", "LV", "MT", "MX", "MY", "NG", "NL", "NO", "NZ", "PE", "PH", "PK", "PL", "PR", "PT", "RO", "RU",
            "SA", "SE", "SG", "SI", "SK", "TH", "TR", "TT", "TW", "UA", "US", "VN", "ZA", "ZW",
        ];
        Assert.Equal(expected, lines.Select(l => l.Split(' ')[0]).Order(StringComparer.Ordinal).ToArray());
        Assert.All(lines, l => Assert.Contains(l.Split(' ')[1].TrimEnd(':'), new[] { "stub", "dropped", "ready" }));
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
