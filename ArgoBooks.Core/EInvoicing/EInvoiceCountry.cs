using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.EInvoicing;

/// <summary>The countries whose official e-invoicing Argo takes part in.</summary>
public enum EInvoiceCountry
{
    Poland,
    Hungary,
    Italy,
    Greece,
    Romania,
    Croatia,
    Slovakia,
    Germany,
    Mexico,
    Spain,
    Peru,
    Chile
}

/// <summary>Finds a company's e-invoicing country and the names its tax system goes by.</summary>
public static class EInvoiceCountries
{
    public static IReadOnlyList<EInvoiceCountry> All { get; } = Enum.GetValues<EInvoiceCountry>();

    /// <summary>The company's e-invoicing country whatever its release flag, or null for a country without one.</summary>
    public static EInvoiceCountry? Of(CompanyData? data) => FromName(data?.Settings.Company.Country);

    /// <summary>The company's e-invoicing country once that country is released, or null.</summary>
    public static EInvoiceCountry? For(CompanyData? data) =>
        Of(data) is { } country && EInvoicingRelease.IsOn(country) ? country : null;

    /// <summary>The country for a name, alias or ISO code, or null when it has no e-invoicing in Argo.</summary>
    public static EInvoiceCountry? FromName(string? country) => Countries.Find(country)?.Code switch
    {
        "PL" => EInvoiceCountry.Poland,
        "HU" => EInvoiceCountry.Hungary,
        "IT" => EInvoiceCountry.Italy,
        "GR" => EInvoiceCountry.Greece,
        "RO" => EInvoiceCountry.Romania,
        "HR" => EInvoiceCountry.Croatia,
        "SK" => EInvoiceCountry.Slovakia,
        "DE" => EInvoiceCountry.Germany,
        "MX" => EInvoiceCountry.Mexico,
        // Spain, Peru and Chile count only once released, so their companies see no e-invoicing fields before then.
        "ES" when Services.Spain.SpainRelease.Ready => EInvoiceCountry.Spain,
        "PE" when Peruvian.PeruRelease.Ready => EInvoiceCountry.Peru,
        "CL" when Chilean.ChileRelease.Ready => EInvoiceCountry.Chile,
        _ => null
    };

    public static string IsoCode(EInvoiceCountry country) => country switch
    {
        EInvoiceCountry.Poland => "PL",
        EInvoiceCountry.Hungary => "HU",
        EInvoiceCountry.Italy => "IT",
        EInvoiceCountry.Greece => "GR",
        EInvoiceCountry.Romania => "RO",
        EInvoiceCountry.Croatia => "HR",
        EInvoiceCountry.Slovakia => "SK",
        EInvoiceCountry.Mexico => "MX",
        EInvoiceCountry.Peru => "PE",
        EInvoiceCountry.Chile => "CL",
        EInvoiceCountry.Spain => "ES",
        _ => "DE"
    };

    /// <summary>The tax system's own name, which titles the invoices list's status column.</summary>
    public static string SystemName(EInvoiceCountry country) => country switch
    {
        EInvoiceCountry.Poland => "KSeF",
        EInvoiceCountry.Hungary => "NAV",
        EInvoiceCountry.Italy => "SdI",
        EInvoiceCountry.Greece => "myDATA",
        EInvoiceCountry.Romania => "e-Factura",
        EInvoiceCountry.Croatia => "eRačun",
        EInvoiceCountry.Slovakia => "eFaktúra",
        EInvoiceCountry.Mexico => "CFDI",
        EInvoiceCountry.Peru => "SUNAT",
        EInvoiceCountry.Chile => "SII",
        EInvoiceCountry.Spain => "VERI*FACTU",
        _ => "E-Rechnung"
    };
}
