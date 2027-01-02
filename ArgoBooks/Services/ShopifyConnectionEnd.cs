using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>The server's answers that end a Shopify connection, what each is stored as, and what the merchant is told.</summary>
public static class ShopifyConnectionEnd
{
    /// <summary>The EndedReason a refusal stores, or null when the refusal leaves the connection standing.</summary>
    public static string? ReasonFor(string? code) => code switch
    {
        "SHOP_UNINSTALLED" => "uninstalled",
        "CONNECTION_REPLACED" => "replaced",
        "DISCONNECTED" => "disconnected",
        "INVALID_CONNECTION" => "ended",
        _ => null
    };

    /// <summary>What Settings shows for an ended connection, or null while there is nothing to say.</summary>
    public static string? TextFor(string? reason) => reason switch
    {
        "uninstalled" => "Your store uninstalled Argo Books. Install it again to reconnect.".Translate(),
        "replaced" => "This store is now connected to another company.".Translate(),
        "disconnected" => "Disconnected from Shopify.".Translate(),
        "ended" => "Your Shopify connection has ended. Type a new code from the app in Shopify to reconnect.".Translate(),
        _ => null
    };

    /// <summary>Forgets the company's connection when the exception is a refusal that ends it, and returns the text to show; null leaves the connection alone.</summary>
    public static string? TryEnd(CompanyData data, Exception ex)
    {
        if (ex is not ShopifyApiException refusal || ReasonFor(refusal.Code) is not { } reason)
            return null;

        ShopifySyncService.Disconnect(data, reason);
        data.MarkAsModified();
        return TextFor(reason);
    }
}
