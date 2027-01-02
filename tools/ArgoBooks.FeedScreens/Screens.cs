using System.Text.RegularExpressions;

namespace ArgoBooks.FeedScreens;

/// <summary>A screen state drawn in the app and saved as {Name}.png.</summary>
internal sealed record FeedScreen(string Name, string Description, Func<ScreenContext, Task> Show);

/// <summary>What the screens are added to.</summary>
internal sealed partial class ScreenList
{
    public List<FeedScreen> Screens { get; } = [];

    /// <summary>Adds a screen state. The name starts with the design's two-digit number, such as "04-square-review".</summary>
    public void Add(string name, string description, Func<ScreenContext, Task> show) =>
        Screens.Add(new FeedScreen(Checked(name), description, show));

    private static string Checked(string name) =>
        DesignNumber().IsMatch(name)
            ? name
            : throw new ArgumentException($"\"{name}\" should start with the design's two-digit screen number and use lowercase words, like 04-square-review.");

    [GeneratedRegex("^[0-9]{2}[a-z]?(-[a-z0-9]+)+$")]
    private static partial Regex DesignNumber();
}

/// <summary>Every registered screen, in the design's order.</summary>
internal static class ScreenCatalog
{
    public static IReadOnlyList<FeedScreen> Screens { get; }

    static ScreenCatalog()
    {
        var list = new ScreenList();
        FeedScreensList.Register(list);
        var twice = list.Screens.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (twice.Count > 0)
            throw new InvalidOperationException($"More than one screen is called {string.Join(", ", twice)}.");
        Screens = [.. list.Screens.OrderBy(s => s.Name, StringComparer.Ordinal)];
    }
}
