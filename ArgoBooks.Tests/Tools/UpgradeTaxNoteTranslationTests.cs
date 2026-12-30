using System.Text.Json;
using System.Text.RegularExpressions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.Tools;

/// <summary>The website sends its tax notes in English, so each one needs a translation in every language the app ships.</summary>
public class UpgradeTaxNoteTranslationTests
{
    private static readonly string[] AppLines =
    [
        "Premium isn't available to buy in your region.",
        "Premium with payroll isn't available to buy in your region.",
    ];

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

    [Fact]
    public void EveryNoteAndTheUnsoldLines_HaveAnOverrideInEveryLanguage()
    {
        string[] files = Directory.GetFiles(Path.Combine(RepoRoot(), "tools", "ArgoBooks.Translations", "overrides"), "*.json");
        Assert.True(files.Length > 50, $"Only {files.Length} override files were found.");

        var missing = new List<string>();
        foreach (string file in files)
        {
            using var overrides = JsonDocument.Parse(File.ReadAllText(file));
            foreach (string text in UpgradePlanPrice.ServerTaxNotes.Concat(AppLines))
            {
                if (!overrides.RootElement.TryGetProperty(text, out var translation) || string.IsNullOrWhiteSpace(translation.GetString()))
                    missing.Add($"{Path.GetFileName(file)}: {text}");
            }
        }

        Assert.Empty(missing);
    }

    // The tool's pattern is private and source-generated, so the test reads it from the tool's source the way the compiler does.
    [Fact]
    public void TheTranslationToolCollectsEveryNote()
    {
        string tool = File.ReadAllText(Path.Combine(RepoRoot(), "tools", "ArgoBooks.Translations", "TranslationGenerator.cs"));
        Match attribute = Regex.Match(tool, @"\[GeneratedRegex\(@""((?:[^""]|"""")*)""\)\]\s*private\s+static\s+partial\s+Regex\s+StaticStringArrayRegex\(\)");
        Assert.True(attribute.Success, "TranslationGenerator.cs has no StaticStringArrayRegex.");
        var arrays = new Regex(attribute.Groups[1].Value.Replace("\"\"", "\""));

        string source = File.ReadAllText(Path.Combine(RepoRoot(), "ArgoBooks", "ViewModels", "UpgradePlanPrice.cs"));
        var collected = arrays.Matches(source)
            .SelectMany(m => Regex.Matches(m.Groups[1].Value, @"""([^""]+)""").Select(s => s.Groups[1].Value))
            .ToHashSet();

        Assert.All(UpgradePlanPrice.ServerTaxNotes, note => Assert.Contains(note, collected));
    }
}
