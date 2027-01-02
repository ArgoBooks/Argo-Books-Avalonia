namespace ArgoBooks.Core.EInvoicing.Checks;

/// <summary>The rule set a document is written and checked against: EN 16931 alone or one of its national or network specifications.</summary>
public enum EInvoiceProfile
{
    En16931,
    PeppolBis,
    XRechnung,
    CiusRo,
    HrCius,
    ZugferdEn16931,
    /// <summary>Singapore's PINT SG Billing, the InvoiceNow format IRAS's GST InvoiceNow Requirement builds on.</summary>
    PintSg
}

public static class EInvoiceProfiles
{
    public const string En16931Id = "urn:cen.eu:en16931:2017";
    public const string PeppolId = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0";
    public const string XRechnungId = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0";
    public const string CiusRoId = "urn:cen.eu:en16931:2017#compliant#urn:efactura.mfinante.ro:CIUS-RO:1.0.1";
    public const string HrCiusId = "urn:cen.eu:en16931:2017#compliant#urn:mfin.gov.hr:cius-2025:1.0#conformant#urn:mfin.gov.hr:ext-2025:1.0";
    public const string PeppolProcess = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
    public const string PintSgId = "urn:peppol:pint:billing-1@sg-1";
    public const string PintProcess = "urn:peppol:bis:billing";

    /// <summary>BT-24, the specification identifier the profile's files carry.</summary>
    public static string SpecificationId(EInvoiceProfile profile) => profile switch
    {
        EInvoiceProfile.PeppolBis => PeppolId,
        EInvoiceProfile.XRechnung => XRechnungId,
        EInvoiceProfile.CiusRo => CiusRoId,
        EInvoiceProfile.HrCius => HrCiusId,
        EInvoiceProfile.PintSg => PintSgId,
        _ => En16931Id
    };

    /// <summary>BT-23, the business process the profile's files carry when the document names none.</summary>
    public static string? BusinessProcess(EInvoiceProfile profile) => profile switch
    {
        EInvoiceProfile.PeppolBis or EInvoiceProfile.XRechnung => PeppolProcess,
        EInvoiceProfile.HrCius => "P1",
        EInvoiceProfile.PintSg => PintProcess,
        _ => null
    };

    /// <summary>The profile a received file says it follows, from its specification identifier.</summary>
    public static EInvoiceProfile? FromSpecification(string? id)
    {
        var value = id?.Trim();
        if (string.IsNullOrEmpty(value))
            return null;
        if (value.StartsWith(PintSgId, StringComparison.Ordinal))
            return EInvoiceProfile.PintSg;
        if (value.StartsWith(PeppolId, StringComparison.Ordinal))
            return EInvoiceProfile.PeppolBis;
        if (value.StartsWith("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3", StringComparison.Ordinal))
            return EInvoiceProfile.XRechnung;
        if (value.Contains("urn:efactura.mfinante.ro:CIUS-RO", StringComparison.Ordinal))
            return EInvoiceProfile.CiusRo;
        if (value.Contains("urn:mfin.gov.hr:cius", StringComparison.Ordinal))
            return EInvoiceProfile.HrCius;
        if (value.StartsWith(En16931Id, StringComparison.Ordinal))
            return EInvoiceProfile.En16931;
        return null;
    }
}
