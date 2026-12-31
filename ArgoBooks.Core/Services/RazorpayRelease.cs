using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.India;

namespace ArgoBooks.Core.Services;

/// <summary>Whether Razorpay is switched on, which waits until a real connection and payment have been tested.</summary>
public static class RazorpayRelease
{
    public static bool Ready { get; internal set; }

    /// <summary>Razorpay takes on only Indian businesses, so the app offers it only to an Indian company.</summary>
    public static bool IsOfferedTo(CompanyData? data) => Ready && IndiaCompany.Is(data);
}
