using System.Reflection;
using System.Text.RegularExpressions;

namespace ArgoBooks.IndiaScreens;

/// <summary>
/// One builder's screens. Every class that implements it is found when the tool starts, so each group
/// registers its screens in its own file and no shared list is ever edited.
/// </summary>
internal interface IScreenGroup
{
    void Register(ScreenList screens);
}

/// <summary>A screen state, drawn in the app in light and dark and saved as {Name}-light.png and {Name}-dark.png.</summary>
internal sealed record IndiaScreen(string Group, string Name, string Description, Func<ScreenContext, Task> Show);

/// <summary>A document made by the app's own PDF renderer and saved as {Name}.pdf, with a PNG of each page.</summary>
internal sealed record IndiaDocument(string Group, string Name, string Description, Func<DocumentContext, Task> Make);

/// <summary>What a group adds its screens and documents to.</summary>
internal sealed partial class ScreenList(string group)
{
    public List<IndiaScreen> Screens { get; } = [];

    public List<IndiaDocument> Documents { get; } = [];

    /// <summary>Adds a screen state. The name starts with the design's number, such as "S15-gstr1-tables".</summary>
    public void Add(string name, string description, Func<ScreenContext, Task> show) =>
        Screens.Add(new IndiaScreen(group, Checked(name), description, show));

    public void Add(string name, string description, Action<ScreenContext> show) =>
        Add(name, description, context =>
        {
            show(context);
            return Task.CompletedTask;
        });

    /// <summary>Adds a document, such as "S8-invoice", which hands its HTML or PDF to the context to save.</summary>
    public void AddDocument(string name, string description, Func<DocumentContext, Task> make) =>
        Documents.Add(new IndiaDocument(group, Checked(name), description, make));

    private static string Checked(string name) =>
        DesignNumber().IsMatch(name)
            ? name
            : throw new ArgumentException($"\"{name}\" should start with the design's screen number and use lowercase words, like S15-gstr1-tables.");

    [GeneratedRegex("^[SPTI][0-9]+[a-z]?(-[a-z0-9]+)+$")]
    private static partial Regex DesignNumber();
}

/// <summary>Every registered screen and document, from every group.</summary>
internal static class ScreenCatalog
{
    public static IReadOnlyList<IndiaScreen> Screens { get; }

    public static IReadOnlyList<IndiaDocument> Documents { get; }

    public static IReadOnlyList<string> Groups { get; }

    static ScreenCatalog()
    {
        var groups = typeof(ScreenCatalog).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IScreenGroup).IsAssignableFrom(t))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        var screens = new List<IndiaScreen>();
        var documents = new List<IndiaDocument>();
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

        Screens = [.. screens.OrderBy(s => s.Name, DesignOrder.Instance)];
        Documents = [.. documents.OrderBy(d => d.Name, DesignOrder.Instance)];
        Groups = groups.Select(GroupName).ToList();
    }

    /// <summary>A group is named after its class without "Group": SetupGroup is "Setup".</summary>
    private static string GroupName(MemberInfo type) =>
        type.Name.EndsWith("Group", StringComparison.Ordinal) ? type.Name[..^"Group".Length] : type.Name;

    /// <summary>Sorts S2 before S10, and keeps the design's order of sections: S, P, T, then I.</summary>
    private sealed class DesignOrder : IComparer<string>
    {
        public static readonly DesignOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            var (a, b) = (Key(x ?? ""), Key(y ?? ""));
            var bySection = "SPTI".IndexOf(a.Section).CompareTo("SPTI".IndexOf(b.Section));
            if (bySection != 0)
                return bySection;
            var byNumber = a.Number.CompareTo(b.Number);
            return byNumber != 0 ? byNumber : string.CompareOrdinal(a.Words, b.Words);
        }

        private static (char Section, int Number, string Words) Key(string name)
        {
            var digits = new string(name.Skip(1).TakeWhile(char.IsAsciiDigit).ToArray());
            return (name.Length > 0 ? name[0] : ' ', int.TryParse(digits, out var n) ? n : 0, name[(1 + digits.Length)..]);
        }
    }
}
