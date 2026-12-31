namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>The software block every NAV request carries (interface specification 1.6.3).</summary>
public static class NavSoftware
{
    /// <summary>Argo's softwareId, 18 digits, capitals or hyphens; a placeholder until the owner picks the real value.</summary>
    public const string SoftwareId = "CA0000000ARGOBOOKS";

    public const string SoftwareName = "Argo Books";

    public const string Operation = "LOCAL_SOFTWARE";

    public const string DeveloperName = "Argo Books";

    /// <summary>The developer contact NAV writes to about the software. A placeholder until the owner picks the address.</summary>
    public const string DeveloperContact = "support@argorobots.com";

    public const string DeveloperCountry = "CA";

    /// <summary>The app's version as major.minor.patch, which fits softwareMainVersion's 15 characters.</summary>
    public static string MainVersion
    {
        get
        {
            var version = typeof(NavSoftware).Assembly.GetName().Version ?? new Version(1, 0, 0);
            return $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        }
    }
}
