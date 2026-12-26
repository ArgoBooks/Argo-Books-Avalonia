using Avalonia.Controls;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Navigation;

/// <summary>Page slides in from the right within its tab; FullScreen rises over the tabs and hides the bar; Sheet opens as a bottom sheet.</summary>
public enum RouteKind { Page, FullScreen, Sheet }

public sealed record RouteDefinition(string Pattern, Func<RouteRequest, Control> Create, RouteKind Kind, string? Title);

/// <summary>The route table: each feature registers its pages from its own module initializer, and the Navigator opens them by name.</summary>
public static class Routes
{
    public const string Home = "home";
    public const string Transactions = "transactions";
    public const string Invoices = "invoices";
    public const string More = "more";
    public const string Scan = "capture/scan";
    public const string Import = "capture/import";
    public const string SharedFiles = "capture/shared";
    public const string Drafts = "capture/drafts";
    public const string NewTransaction = "transaction/new";
    public const string NewExpense = "transaction/new?kind=expense";
    public const string NewRevenue = "transaction/new?kind=revenue";
    public const string NewInvoice = "invoice/new";
    public const string NewTrip = "trip/new";
    public const string QuickAdd = "quick-add";
    public const string Onboarding = "onboarding";
    public const string Lock = "lock";
    public const string Settings = "settings";

    private static readonly object Gate = new();
    private static readonly List<RouteDefinition> Definitions = [];

    /// <summary>Adds a route such as "invoice/{id}"; literal segments win over parameters, so "invoice/new" beats "invoice/{id}".</summary>
    public static void Register(string pattern, Func<RouteRequest, Control> create, RouteKind kind = RouteKind.Page, string? title = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentNullException.ThrowIfNull(create);
        lock (Gate)
        {
            Definitions.RemoveAll(d => string.Equals(d.Pattern, pattern.Trim('/'), StringComparison.OrdinalIgnoreCase));
            Definitions.Add(new RouteDefinition(pattern.Trim('/'), create, kind, title));
        }
    }

    public static IReadOnlyList<RouteDefinition> All
    {
        get { lock (Gate) return Definitions.ToList(); }
    }

    public static bool IsRegistered(string route) => Match(RouteRequest.Parse(route).Path) is not null;

    public static string Transaction(string id) => "transaction/" + Uri.EscapeDataString(id);
    public static string Pending(string id) => "pending/" + Uri.EscapeDataString(id);
    public static string Invoice(string id) => "invoice/" + Uri.EscapeDataString(id);
    public static string Customer(string id) => "customer/" + Uri.EscapeDataString(id);
    public static string Supplier(string id) => "supplier/" + Uri.EscapeDataString(id);
    public static string Product(string id) => "product/" + Uri.EscapeDataString(id);
    public static string Quote(string id) => "quote/" + Uri.EscapeDataString(id);
    public static string Trip(string id) => "trip/" + Uri.EscapeDataString(id);
    public static string PayRun(string id) => "payrun/" + Uri.EscapeDataString(id);

    internal static (RouteDefinition Definition, Dictionary<string, string> Values)? Match(string path)
    {
        var segments = Split(path);
        (RouteDefinition, Dictionary<string, string>)? best = null;
        var bestScore = -1;
        lock (Gate)
        {
            foreach (var definition in Definitions)
            {
                var pattern = Split(definition.Pattern);
                if (pattern.Length != segments.Length)
                    continue;
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var score = 0;
                var ok = true;
                for (var i = 0; i < pattern.Length && ok; i++)
                {
                    if (pattern[i].StartsWith('{') && pattern[i].EndsWith('}'))
                        values[pattern[i][1..^1]] = Uri.UnescapeDataString(segments[i]);
                    else if (string.Equals(pattern[i], segments[i], StringComparison.OrdinalIgnoreCase))
                        score++;
                    else
                        ok = false;
                }
                if (ok && score > bestScore)
                {
                    best = (definition, values);
                    bestScore = score;
                }
            }
        }
        return best;
    }

    /// <summary>A readable title for a route nobody has registered yet, shown on its stand-in page.</summary>
    internal static string FallbackTitle(string path)
    {
        var first = Split(path).FirstOrDefault() ?? path;
        return first switch
        {
            "home" => "Home".Translate(),
            "transactions" => "Transactions".Translate(),
            "invoices" => "Invoices".Translate(),
            "more" => "More".Translate(),
            "capture" => "Scan".Translate(),
            "transaction" => path.EndsWith("new", StringComparison.Ordinal) ? "Add transaction".Translate() : "Transaction".Translate(),
            "invoice" => path.EndsWith("new", StringComparison.Ordinal) ? "New invoice".Translate() : "Invoice".Translate(),
            "trip" => path.EndsWith("new", StringComparison.Ordinal) ? "Log a trip".Translate() : "Trip".Translate(),
            _ => char.ToUpperInvariant(first[0]) + first[1..].Replace('-', ' ')
        };
    }

    private static string[] Split(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>One opened route: its path values and query ("invoice/42?tab=history"), plus an optional object handed over in memory.</summary>
public sealed class RouteRequest
{
    private static readonly IReadOnlyDictionary<string, string> NoValues = new Dictionary<string, string>();

    public required string Route { get; init; }

    public required string Path { get; init; }

    public string Pattern { get; init; } = string.Empty;

    public IReadOnlyDictionary<string, string> Values { get; init; } = NoValues;

    public object? Parameter { get; init; }

    public string? Get(string name) => Values.TryGetValue(name, out var value) ? value : null;

    public int? GetInt(string name) => int.TryParse(Get(name), out var value) ? value : null;

    public bool GetBool(string name) => Get(name) is { } value && (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase));

    public T? GetParameter<T>() => Parameter is T value ? value : default;

    public static RouteRequest Parse(string route, object? parameter = null)
    {
        var trimmed = route.Trim().Trim('/');
        var queryAt = trimmed.IndexOf('?');
        var path = queryAt < 0 ? trimmed : trimmed[..queryAt];
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (queryAt >= 0)
        {
            foreach (var pair in trimmed[(queryAt + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var equals = pair.IndexOf('=');
                var key = Uri.UnescapeDataString(equals < 0 ? pair : pair[..equals]);
                values[key] = equals < 0 ? string.Empty : Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' '));
            }
        }
        return new RouteRequest { Route = trimmed, Path = path.Trim('/'), Values = values, Parameter = parameter };
    }

    internal RouteRequest WithMatch(string pattern, IReadOnlyDictionary<string, string> pathValues)
    {
        var merged = new Dictionary<string, string>(Values, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in pathValues)
            merged[key] = value;
        return new RouteRequest { Route = Route, Path = Path, Pattern = pattern, Values = merged, Parameter = Parameter };
    }

    public override string ToString() => Route;
}

/// <summary>Optional page hooks; the Navigator calls them on the page and on its DataContext.</summary>
public interface INavigationAware
{
    /// <summary>The page is shown: first opened, or uncovered again by going back.</summary>
    void OnNavigatedTo(RouteRequest request) { }

    /// <summary>Another page covered this one, or it was closed.</summary>
    void OnNavigatedFrom() { }

    /// <summary>The page left the back stack for good.</summary>
    void OnClosed() { }
}

/// <summary>Lets a page keep the user on it when back is pressed, such as to confirm leaving unsaved changes.</summary>
public interface IBackAware
{
    /// <summary>Returns true when the page handled back itself.</summary>
    bool OnBackRequested();
}

/// <summary>A page that scrolls back to the top when its tab is tapped again.</summary>
public interface IScrollToTop
{
    /// <summary>Returns false when it was already at the top.</summary>
    bool ScrollToTop();
}

public enum ShellTab { Home, Transactions, Invoices, More }
