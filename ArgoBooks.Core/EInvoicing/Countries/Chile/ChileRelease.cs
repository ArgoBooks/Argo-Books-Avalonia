namespace ArgoBooks.Core.EInvoicing.Chilean;

/// <summary>Whether Chilean DTEs through the business's own SimpleAPI account are switched on.</summary>
public static class ChileRelease
{
    /// <summary>Stays off until a real business has passed the SII's certification and sent a DTE through its SimpleAPI account.</summary>
    public static bool Ready { get; internal set; }
}
