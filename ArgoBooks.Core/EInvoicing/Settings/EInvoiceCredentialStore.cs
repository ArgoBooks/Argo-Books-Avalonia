using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Settings;

/// <summary>Keeps e-invoicing secrets in the company file only while its password encrypts them, and takes them out of copies.</summary>
public static class EInvoiceCredentialStore
{
    /// <summary>True when the company file has a password, which is what encrypts the secrets kept in it.</summary>
    public static bool CanStore(bool fileHasPassword) => fileHasPassword;

    /// <summary>Changes the company's secrets, or changes nothing and returns false when the file has no password.</summary>
    public static bool Set(CompanyData data, bool fileHasPassword, Action<EInvoiceCredentials> change)
    {
        if (!CanStore(fileHasPassword))
            return false;

        change((data.Settings.EInvoicing ??= new EInvoicingSettings()).Credentials);
        return true;
    }

    /// <summary>True when the company keeps any e-invoicing secret.</summary>
    public static bool HasAny(CompanyData data) => data.Settings.EInvoicing is { Credentials.IsEmpty: false };

    /// <summary>Clears every secret from a copy of the company, such as the one an accountant gets.</summary>
    public static void StripAll(CompanyData copy)
    {
        if (copy.Settings.EInvoicing != null)
            copy.Settings.EInvoicing.Credentials = new EInvoiceCredentials();
    }

    /// <summary>The company's saved settings file with every secret cleared, keeping each other value as it was written.</summary>
    public static string StripAll(string settingsJson)
    {
        JsonNode? settings = JsonNode.Parse(settingsJson);
        if (settings?["eInvoicing"] is not JsonObject eInvoicing || !eInvoicing.ContainsKey("credentials"))
            return settingsJson;

        eInvoicing["credentials"] = new JsonObject();
        return settings.ToJsonString(FileService.JsonOptions);
    }
}
