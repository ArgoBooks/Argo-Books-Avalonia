namespace ArgoBooks.Core.EInvoicing.Peruvian;

/// <summary>Whether Peruvian e-invoicing through the business's own Nubefact account is switched on.</summary>
public static class PeruRelease
{
    /// <summary>Stays off until a comprobante has gone to SUNAT through a real business's Nubefact account.</summary>
    public static bool Ready { get; internal set; }
}
