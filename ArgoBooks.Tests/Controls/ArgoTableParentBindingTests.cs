using System.Xml.Linq;
using Xunit;

namespace ArgoBooks.Tests.Controls;

/// <summary>
/// A binding to the surrounding table's spacing finds nothing outside a table, so the row it spaces runs its items
/// together with no gap at all.
/// </summary>
public class ArgoTableParentBindingTests
{
    [Fact]
    public void EveryBindingToTheTable_SitsInsideATable()
    {
        var outside = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "ArgoBooks"), "*.axaml", SearchOption.AllDirectories))
        {
            foreach (var element in XDocument.Load(file).Descendants())
            {
                foreach (var attribute in element.Attributes().Where(a => a.Value.Contains("$parent[table:ArgoTable]")))
                {
                    if (!element.Ancestors().Any(a => a.Name.LocalName == "ArgoTable"))
                        outside.Add($"{Path.GetFileName(file)}: {element.Name.LocalName}.{attribute.Name.LocalName}");
                }
            }
        }

        Assert.Empty(outside);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }
}
