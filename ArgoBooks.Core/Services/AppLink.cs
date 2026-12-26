namespace ArgoBooks.Core.Services;

/// <summary>An argobooks:// link that asks the app to do something, such as the Shopify app's Open in Argo Books button.</summary>
public sealed record AppLink(string Target)
{
    private const string Scheme = "argobooks";
    private static readonly string[] KnownTargets = ["shopify"];

    /// <summary>The link a value holds, or null when it is another scheme, empty or names a target the app does not know.</summary>
    public static AppLink? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri))
            return null;
        if (!string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase))
            return null;

        var target = uri.Host.ToLowerInvariant();
        return KnownTargets.Contains(target) ? new AppLink(target) : null;
    }
}
