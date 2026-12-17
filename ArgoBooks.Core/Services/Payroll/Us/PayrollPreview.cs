namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>Switches the unfinished US payroll screens on, so a released build keeps behaving as before.</summary>
public static class PayrollPreview
{
    /// <summary>True in Debug builds and false in Release builds unless something turns it on.</summary>
    public static bool Enabled { get; set; } =
#if DEBUG
        true;
#else
        false;
#endif
}
