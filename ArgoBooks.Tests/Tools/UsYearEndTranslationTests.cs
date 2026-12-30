using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace ArgoBooks.Tests.Tools;

/// <summary>Checks that the translation tool collects every sentence the US year-end window translates, whole.</summary>
public class UsYearEndTranslationTests
{
    private static readonly string[] AppliedForNotes =
    [
        "If you gave {0} a W-2 showing “Applied For”, download their W-2 again, write “CORRECTED” on the new copies and give those to them.",
        "If you gave any of them a W-2 showing “Applied For”, download their W-2s again, write “CORRECTED” on the new copies and give those to them.",
        "{0} has no valid Social Security number yet, so their W-2 shows “Applied For” in box a.",
        "{0} have no valid Social Security numbers yet, so their W-2s show “Applied For” in box a.",
    ];

    // A whole C# string literal, escapes included, that is handed to Translate() or TranslateFormat().
    private static readonly Regex TranslatedLiterals = new(@"""((?:[^""\\\r\n]|\\.)*)""\s*\.Translate(?:Format)?\b");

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

    // The tool's patterns are private and source-generated, so the test reads them from the tool's source the way the compiler does.
    private static Regex ToolPattern(string name)
    {
        string tool = File.ReadAllText(Path.Combine(RepoRoot(), "tools", "ArgoBooks.Translations", "TranslationGenerator.cs"));
        Match attribute = Regex.Match(tool, $@"\[GeneratedRegex\(@""((?:[^""]|"""")*)""\)\]\s*private\s+static\s+partial\s+Regex\s+{name}\(\)");
        Assert.True(attribute.Success, $"TranslationGenerator.cs has no {name}.");
        return new Regex(attribute.Groups[1].Value.Replace("\"\"", "\""));
    }

    [Fact]
    public void EverySentenceTheYearEndWindowTranslatesIsCollectedWhole()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "ArgoBooks", "ViewModels", "UsYearEndModalViewModel.cs"));
        var collected = new[] { ToolPattern("StringTranslateRegex"), ToolPattern("StringTranslateFormatRegex") }
            .SelectMany(p => p.Matches(source).Select(m => m.Groups[1].Value))
            .ToHashSet();

        var literals = TranslatedLiterals.Matches(source).Select(m => m.Groups[1].Value).ToList();

        Assert.True(literals.Count > 50, $"Only {literals.Count} translated sentences were found in the year-end window.");
        Assert.DoesNotContain(literals, l => !collected.Contains(l));
        Assert.All(AppliedForNotes, note => Assert.Contains(note, collected));
    }

    [Fact]
    public void TheAppliedForNotesHaveAnOverrideInEveryLanguage()
    {
        string[] files = Directory.GetFiles(Path.Combine(RepoRoot(), "tools", "ArgoBooks.Translations", "overrides"), "*.json");
        Assert.Equal(53, files.Length);

        var missing = new List<string>();
        foreach (string file in files)
        {
            using var overrides = JsonDocument.Parse(File.ReadAllText(file));
            foreach (string note in AppliedForNotes)
            {
                if (!overrides.RootElement.TryGetProperty(note, out var translation)
                    || translation.GetString() is not { } text
                    || text.Contains("{0}") != note.Contains("{0}")
                    || !text.Contains("Applied For"))
                {
                    missing.Add($"{Path.GetFileName(file)}: {note}");
                }
            }
        }

        Assert.Empty(missing);
    }
}
