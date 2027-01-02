using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Pakistan;

/// <summary>Whether Pakistan's features are switched on: FBR Digital Invoicing through PRAL, the FBR invoice, Annex-C and the STR-7.</summary>
public static class PakistanRelease
{
    /// <summary>Stays off until an invoice has been posted to FBR with a real business's own token.</summary>
    public static bool Ready { get; internal set; }

    /// <summary>Whether the app shows Pakistan's features to this company.</summary>
    public static bool IsOn(CompanyData? data) => Ready && FbrDigitalInvoicing.Is(data);
}
