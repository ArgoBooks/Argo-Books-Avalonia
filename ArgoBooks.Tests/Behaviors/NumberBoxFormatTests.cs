using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace ArgoBooks.Tests.Behaviors;

/// <summary>
/// A number box only accepts digits and one ".", so the format it shows its number in has to be
/// one it accepts back, or a price of 1,234.50 can't be edited at all.
/// </summary>
public class NumberBoxFormatTests
{
    [Fact]
    public void EveryDecimalBox_ShowsItsNumberInAFormItAccepts()
    {
        var unEditable = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "ArgoBooks"), "*.axaml", SearchOption.AllDirectories))
        {
            foreach (var box in XDocument.Load(file).Descendants().Where(IsDecimalOnly))
            {
                var binding = box.Attribute("Text")?.Value ?? "";
                if (DisplayFormat(binding) is not { } format)
                    continue;

                var shown = 1234567.891m.ToString(format, CultureInfo.InvariantCulture);
                if (!Regex.IsMatch(shown, @"^-?[0-9]*\.?[0-9]*$"))
                    unEditable.Add($"{Path.GetFileName(file)}: {binding}");
            }
        }

        Assert.Empty(unEditable);
    }

    private static bool IsDecimalOnly(XElement element) =>
        element.Attributes().Any(a => a.Name.LocalName == "NumericInputBehavior.IsDecimalOnly" && a.Value == "True");

    /// <summary>The format the box's binding writes its number in, when it's one this test can read.</summary>
    private static string? DisplayFormat(string binding)
    {
        if (Regex.Match(binding, @"StringFormat='?\{\}\{0:([^}]+)\}") is { Success: true } stringFormat)
            return stringFormat.Groups[1].Value;
        if (!binding.Contains("NullableDecimalConverter"))
            return null;
        return Regex.Match(binding, @"ConverterParameter=([^,}\s]+)") is { Success: true } parameter
            ? parameter.Groups[1].Value.Trim('\'')
            : "0.00";
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }
}
