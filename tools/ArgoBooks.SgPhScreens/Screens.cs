using System.Text.RegularExpressions;

namespace ArgoBooks.SgPhScreens;

/// <summary>A screen state drawn in the app and saved as {Name}.png, or a document one of the app's renderers makes, saved as {Name}.pdf and {Name}.png.</summary>
internal sealed record DesignScreen(string Name, string Description, Func<ScreenContext, Task>? Show, Func<DocumentContext, Task>? Document = null);

/// <summary>What the screens are added to.</summary>
internal sealed partial class ScreenList
{
    public List<DesignScreen> Screens { get; } = [];

    /// <summary>Adds a screen state. The name starts with the design's two-digit number, such as "06-invoice-editor".</summary>
    public void Add(string name, string description, Func<ScreenContext, Task> show) =>
        Screens.Add(new DesignScreen(Checked(name), description, show));

    public void Add(string name, string description, Action<ScreenContext> show) =>
        Add(name, description, context =>
        {
            show(context);
            return Task.CompletedTask;
        });

    /// <summary>Adds a document, such as a payslip, made by one of the app's own renderers.</summary>
    public void AddDocument(string name, string description, Func<DocumentContext, Task> make) =>
        Screens.Add(new DesignScreen(Checked(name), description, null, make));

    private static string Checked(string name) =>
        DesignNumber().IsMatch(name)
            ? name
            : throw new ArgumentException($"\"{name}\" should start with the design's two-digit screen number and use lowercase words, like 06-invoice-editor.");

    [GeneratedRegex("^[0-9]{2}[a-z]?(-[a-z0-9]+)+$")]
    private static partial Regex DesignNumber();
}

/// <summary>Every registered screen, in the design's order.</summary>
internal static class ScreenCatalog
{
    public static IReadOnlyList<DesignScreen> Screens { get; }

    static ScreenCatalog()
    {
        var list = new ScreenList();
        SgPhScreens.Register(list);
        BirVoidScreens.Register(list);
        WithholdingScreens.Register(list);
        SgPhUserScreens.Register(list);
        var twice = list.Screens.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (twice.Count > 0)
            throw new InvalidOperationException($"More than one screen is called {string.Join(", ", twice)}.");
        Screens = [.. list.Screens.OrderBy(s => s.Name, StringComparer.Ordinal)];
    }
}
