using System.Reflection;
using System.Text.RegularExpressions;

namespace ArgoBooks.NonprofitScreens;

/// <summary>A screen state drawn in the app and saved as {Name}.png, or a document one of the app's renderers makes, saved as {Name}.pdf and {Name}.png.</summary>
internal sealed record NpScreen(string Name, string Description, Func<ScreenContext, Task>? Show, Func<DocumentContext, Task>? Document = null);

/// <summary>What the screens are added to.</summary>
internal sealed partial class ScreenList
{
    public List<NpScreen> Screens { get; } = [];

    /// <summary>Adds a screen state. The name starts with the design's two-digit number, such as "03-grants-page".</summary>
    public void Add(string name, string description, Func<ScreenContext, Task> show) =>
        Screens.Add(new NpScreen(Checked(name), description, show));

    public void Add(string name, string description, Action<ScreenContext> show) =>
        Add(name, description, context =>
        {
            show(context);
            return Task.CompletedTask;
        });

    /// <summary>Adds a document, such as a donation receipt, made by one of the app's own renderers.</summary>
    public void AddDocument(string name, string description, Func<DocumentContext, Task> make) =>
        Screens.Add(new NpScreen(Checked(name), description, null, make));

    private static string Checked(string name) =>
        DesignNumber().IsMatch(name)
            ? name
            : throw new ArgumentException($"\"{name}\" should start with the design's two-digit screen number and use lowercase words, like 03-grants-page.");

    [GeneratedRegex("^[0-9]{2}[a-z]?(-[a-z0-9]+)+$")]
    private static partial Regex DesignNumber();
}

/// <summary>Every registered screen, in the design's order, from every class in the tool with a static Register(ScreenList) method.</summary>
internal static class ScreenCatalog
{
    public static IReadOnlyList<NpScreen> Screens { get; }

    static ScreenCatalog()
    {
        var list = new ScreenList();
        foreach (var register in typeof(ScreenCatalog).Assembly.GetTypes()
                     .Select(t => t.GetMethod("Register", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, [typeof(ScreenList)]))
                     .OfType<MethodInfo>())
            register.Invoke(null, [list]);
        var twice = list.Screens.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (twice.Count > 0)
            throw new InvalidOperationException($"More than one screen is called {string.Join(", ", twice)}.");
        Screens = [.. list.Screens.OrderBy(s => s.Name, StringComparer.Ordinal)];
    }
}
