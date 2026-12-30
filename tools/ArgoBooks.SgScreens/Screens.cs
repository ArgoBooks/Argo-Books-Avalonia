using System.Reflection;
using System.Text.RegularExpressions;

namespace ArgoBooks.SgScreens;

/// <summary>
/// One builder's screens. Every class that implements it is found when the tool starts, so each group
/// registers its screens in its own file and no shared list is ever edited.
/// </summary>
internal interface IScreenGroup
{
    void Register(ScreenList screens);
}

/// <summary>A screen state, drawn in the app in light and dark and saved as {Name}-light.png and {Name}-dark.png.</summary>
internal sealed record SgScreen(string Group, string Name, string Description, Func<ScreenContext, Task> Show);

/// <summary>A document made by the app's own PDF renderer and saved as {Name}.pdf, with a PNG of each page.</summary>
internal sealed record SgDocument(string Group, string Name, string Description, Func<DocumentContext, Task> Make);

/// <summary>What a group adds its screens and documents to.</summary>
internal sealed partial class ScreenList(string group)
{
    public List<SgScreen> Screens { get; } = [];

    public List<SgDocument> Documents { get; } = [];

    /// <summary>Adds a screen state. The name starts with the design's number, such as "P4-employee-pay".</summary>
    public void Add(string name, string description, Func<ScreenContext, Task> show) =>
        Screens.Add(new SgScreen(group, Checked(name), description, show));

    /// <summary>Adds a document, such as "P7-payslip", which hands its PDF to the context to save.</summary>
    public void AddDocument(string name, string description, Func<DocumentContext, Task> make) =>
        Documents.Add(new SgDocument(group, Checked(name), description, make));

    private static string Checked(string name) =>
        DesignNumber().IsMatch(name)
            ? name
            : throw new ArgumentException($"\"{name}\" should start with the design's screen number and use lowercase words, like P4-employee-pay.");

    [GeneratedRegex("^P[0-9]+(-[a-z0-9]+)+$")]
    private static partial Regex DesignNumber();
}

/// <summary>Every registered screen and document, from every group.</summary>
internal static class ScreenCatalog
{
    public static IReadOnlyList<SgScreen> Screens { get; }

    public static IReadOnlyList<SgDocument> Documents { get; }

    public static IReadOnlyList<string> Groups { get; }

    static ScreenCatalog()
    {
        var groups = typeof(ScreenCatalog).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IScreenGroup).IsAssignableFrom(t))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        var screens = new List<SgScreen>();
        var documents = new List<SgDocument>();
        foreach (var type in groups)
        {
            var list = new ScreenList(GroupName(type));
            ((IScreenGroup)Activator.CreateInstance(type)!).Register(list);
            screens.AddRange(list.Screens);
            documents.AddRange(list.Documents);
        }

        var twice = screens.Select(s => s.Name).Concat(documents.Select(d => d.Name))
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (twice.Count > 0)
            throw new InvalidOperationException($"More than one screen or document is called {string.Join(", ", twice)}.");

        Screens = [.. screens.OrderBy(s => Number(s.Name)).ThenBy(s => s.Name, StringComparer.Ordinal)];
        Documents = [.. documents.OrderBy(d => Number(d.Name)).ThenBy(d => d.Name, StringComparer.Ordinal)];
        Groups = groups.Select(GroupName).ToList();
    }

    /// <summary>A group is named after its class without "Group": SgPayrollGroup is "SgPayroll".</summary>
    private static string GroupName(MemberInfo type) =>
        type.Name.EndsWith("Group", StringComparison.Ordinal) ? type.Name[..^"Group".Length] : type.Name;

    // P2 sorts before P10.
    private static int Number(string name) => int.Parse(new string(name.Skip(1).TakeWhile(char.IsAsciiDigit).ToArray()));
}
