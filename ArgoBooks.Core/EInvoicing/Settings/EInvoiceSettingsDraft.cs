using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Settings;

/// <summary>Copies of a company's e-invoicing setup for a settings page to edit, and the way its edits go back.</summary>
public static class EInvoiceSettingsDraft
{
    /// <summary>A separate copy of <paramref name="value"/>, as the company file would read it back.</summary>
    public static T Copy<T>(T value) where T : class =>
        (T)JsonSerializer.Deserialize(JsonSerializer.Serialize(value, value.GetType(), FileService.JsonOptions), value.GetType(), FileService.JsonOptions)!;

    /// <summary>The text the company file would keep for <paramref name="value"/>, to tell whether two copies differ.</summary>
    public static string Fingerprint(object? value) =>
        value == null ? string.Empty : JsonSerializer.Serialize(value, value.GetType(), FileService.JsonOptions);

    /// <summary>Sets on <paramref name="live"/> only what the draft changed from <paramref name="loaded"/>, so what the outbox wrote meanwhile stays; true when anything changed.</summary>
    public static bool ApplyChanges(object loaded, object draft, object live)
    {
        var changed = false;
        foreach (var property in live.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length > 0)
                continue;
            var now = property.GetValue(draft);
            if (Fingerprint(property.GetValue(loaded)) == Fingerprint(now))
                continue;
            property.SetValue(live, now == null ? null : Copy(now));
            changed = true;
        }
        return changed;
    }

    /// <summary>Trims each text value, and makes a blank one no value where the setting allows that. Passwords keep their spaces.</summary>
    public static void Tidy(object target)
    {
        var nullability = new NullabilityInfoContext();
        foreach (var property in target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.PropertyType != typeof(string) || !property.CanWrite || property.GetValue(target) is not string text)
                continue;
            if (string.IsNullOrWhiteSpace(text))
            {
                if (nullability.Create(property).WriteState == NullabilityState.Nullable)
                    property.SetValue(target, null);
            }
            else if (!property.Name.EndsWith("Password", StringComparison.Ordinal) && text.Trim() != text)
                property.SetValue(target, text.Trim());
        }
    }

    /// <summary>The company's own sales tax registration, whose number is its VAT number, or null when it has none.</summary>
    public static TaxRegistration? HomeRegistration(CompanyData data) =>
        data.Settings.Company.SalesTaxRegistrations.FirstOrDefault(r => r.IsHome && !r.IsOss);

    /// <summary>A copy of the company holding the page's unsaved setup, for a connection test that must not change the real one.</summary>
    public static CompanyData ForTest(CompanyData data, EInvoiceCountrySettings settings, EInvoiceCredentials credentials,
        CompanyEInvoiceIdentity identity, string? vatNumber)
    {
        // A test may read the company's products and customers, as FBR's test invoices are made from them.
        var copy = new CompanyData { Settings = Copy(data.Settings), Products = [.. data.Products], Customers = [.. data.Customers] };
        var eInvoicing = copy.Settings.EInvoicing ??= new EInvoicingSettings();
        Put(eInvoicing, Copy(settings));
        eInvoicing.Credentials = Copy(credentials);
        copy.Settings.Company.EInvoicing = Copy(identity);
        if (HomeRegistration(copy) is { } home && vatNumber != null)
            home.Number = vatNumber;
        return copy;
    }

    /// <summary>Puts a country's settings in their place, replacing what was there.</summary>
    public static void Put(EInvoicingSettings eInvoicing, EInvoiceCountrySettings settings)
    {
        switch (settings)
        {
            case PolandEInvoiceSettings poland: eInvoicing.Poland = poland; break;
            case HungaryEInvoiceSettings hungary: eInvoicing.Hungary = hungary; break;
            case ItalyEInvoiceSettings italy: eInvoicing.Italy = italy; break;
            case GreeceEInvoiceSettings greece: eInvoicing.Greece = greece; break;
            case RomaniaEInvoiceSettings romania: eInvoicing.Romania = romania; break;
            case CroatiaEInvoiceSettings croatia: eInvoicing.Croatia = croatia; break;
            case SlovakiaEInvoiceSettings slovakia: eInvoicing.Slovakia = slovakia; break;
            case GermanyEInvoiceSettings germany: eInvoicing.Germany = germany; break;
            case MexicoEInvoiceSettings mexico: eInvoicing.Mexico = mexico; break;
            case ColombiaEInvoiceSettings colombia: eInvoicing.Colombia = colombia; break;
            case PeruEInvoiceSettings peru: eInvoicing.Peru = peru; break;
            case ChileEInvoiceSettings chile: eInvoicing.Chile = chile; break;
            case SpainEInvoiceSettings spain: eInvoicing.Spain = spain; break;
            case BrazilEInvoiceSettings brazil: eInvoicing.Brazil = brazil; break;
            case PakistanEInvoiceSettings pakistan: eInvoicing.Pakistan = pakistan; break;
            case SaudiEInvoiceSettings saudi: eInvoicing.SaudiArabia = saudi; break;
            case UaeEInvoiceSettings uae: eInvoicing.Uae = uae; break;
        }
    }
}
