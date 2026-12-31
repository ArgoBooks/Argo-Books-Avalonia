using ArgoBooks.Core.Services.Payroll.Ie.Ros;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>The switch for Argo Books calling Revenue's and NAERSA's services itself, off until their connectivity tests pass (design 6.6, 7.5).</summary>
public static class IeLiveConnection
{
    /// <summary>Off: nothing can reach ROS or NAERSA, and setup shows connecting to ROS as coming later.</summary>
    public const bool Enabled = false;

    internal const string OffMessage = "Argo Books doesn't connect to Revenue or NAERSA yet.";

    /// <exception cref="IePayrollNotSupportedException">The switch is off.</exception>
    public static void EnsureEnabled()
    {
        if (!Enabled)
            throw new IePayrollNotSupportedException(OffMessage);
    }

    /// <summary>The client for ROS's live PAYE services, signing every call with the employer's certificate.</summary>
    /// <exception cref="IePayrollNotSupportedException">The switch is off.</exception>
    public static IeRosClient CreateRosClient(IeRosCertificate certificate, IeRosClientOptions options)
    {
        EnsureEnabled();
        return new IeRosClient(new HttpClientHandler(), certificate, options, IeRosClient.LiveBaseUrl);
    }
}
