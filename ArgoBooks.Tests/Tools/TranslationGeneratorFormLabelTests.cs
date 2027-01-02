using System.Text.RegularExpressions;
using Xunit;

namespace ArgoBooks.Tests.Tools;

/// <summary>Checks the translation tool's pattern for US certificate labels against every certificate field and option in the app's code.</summary>
public class TranslationGeneratorFormLabelTests
{
    private static readonly Regex Calls = new(@"new\s+UsStateForm(?:Field|Option)\s*\(");

    private static readonly Regex LineComments = new(@"(?m)^[\t ]*//.*$");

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

    // The tool's pattern is private and source-generated, so the test reads it from the tool's source the way the compiler does.
    private static Regex LabelPattern()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "tools", "ArgoBooks.Translations", "TranslationGenerator.cs"));
        Match attribute = Regex.Match(source, @"\[GeneratedRegex\(@""((?:[^""]|"""")*)""\)\]\s*private\s+static\s+partial\s+Regex\s+UsStateFormLabelRegex\(\)");
        Assert.True(attribute.Success, "TranslationGenerator.cs has no UsStateFormLabelRegex.");
        return new Regex(attribute.Groups[1].Value.Replace("\"\"", "\""));
    }

    private static IEnumerable<string> CoreSources() =>
        Directory.GetFiles(Path.Combine(RepoRoot(), "ArgoBooks.Core"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(f => LineComments.Replace(File.ReadAllText(f), string.Empty));

    [Fact]
    public void EveryCertificateFieldAndOptionLabelIsCollected()
    {
        Regex labels = LabelPattern();
        int calls = 0;
        int collected = 0;
        foreach (string source in CoreSources())
        {
            calls += Calls.Matches(source).Count;
            collected += labels.Matches(source).Count;
        }

        Assert.True(calls > 200, $"Only {calls} certificate fields and options were found, so the scan missed the state classes.");
        Assert.Equal(calls, collected);
    }

    [Fact]
    public void ALabelWhoseKeyIsAConstantIsCollected()
    {
        string california = File.ReadAllText(Path.Combine(RepoRoot(), "ArgoBooks.Core", "Services", "Payroll", "Us", "States", "CaWithholding.cs"));

        List<string> found = LabelPattern().Matches(california).Select(m => m.Groups[1].Value).ToList();

        Assert.Contains("Filing status", found);
    }
}
