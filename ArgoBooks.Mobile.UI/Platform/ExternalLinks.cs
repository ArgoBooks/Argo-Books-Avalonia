namespace ArgoBooks.Mobile.UI.Platform;

/// <summary>The links that open the app from outside it: shortcuts, widgets, the share screen and, on iPhone, web links.</summary>
public static class ExternalLinks
{
    public const string Scheme = "argobooks";
    public const string Home = "argobooks://home";
    public const string Scan = "argobooks://capture/scan";
    public const string SharedFiles = "argobooks://capture/shared";
    public const string NewExpense = "argobooks://transaction/new?kind=expense";
    public const string NewRevenue = "argobooks://transaction/new?kind=revenue";
    public const string NewInvoice = "argobooks://invoice/new";

    /// <summary>The website folder whose links open the app on an iPhone that has it, such as https://argorobots.com/app/capture/scan.</summary>
    public const string WebPrefix = "/app/";

    private static readonly string[] WebHosts = ["argorobots.com", "www.argorobots.com"];

    private static readonly string[] Allowed = [Home, Scan, SharedFiles, NewExpense, NewRevenue, NewInvoice];

    /// <summary>The app link a link from outside the app stands for, or null when it isn't one of the screens other apps may open.</summary>
    public static Uri? ToAppLink(Uri uri)
    {
        if (!uri.IsAbsoluteUri)
            return null;

        string link;
        if (uri.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            link = $"{Scheme}://{uri.Host}{uri.AbsolutePath}{uri.Query}";
        }
        else if (uri.Scheme == Uri.UriSchemeHttps && WebHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase)
                 && uri.AbsolutePath.StartsWith(WebPrefix, StringComparison.OrdinalIgnoreCase))
        {
            link = $"{Scheme}://{uri.AbsolutePath[WebPrefix.Length..]}{uri.Query}";
        }
        else
        {
            return null;
        }

        // Another app or a web page can send any link, so only the screens the app's own shortcuts open are let through.
        var normalized = link.TrimEnd('/').ToLowerInvariant();
        return Allowed.FirstOrDefault(a => a == normalized) is { } match ? new Uri(match) : null;
    }

    /// <summary>The app link an Android intent's argobooks:// address stands for, or null for anything else.</summary>
    public static Uri? FromAndroidIntent(string? link) =>
        link is not null && link.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(link, UriKind.Absolute, out var uri)
            ? ToAppLink(uri)
            : null;
}
