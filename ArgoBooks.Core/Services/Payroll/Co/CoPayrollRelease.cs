namespace ArgoBooks.Core.Services.Payroll.Co;

/// <summary>Whether Colombian payroll is finished, so Colombian companies get it instead of Canada's.</summary>
public static class CoPayrollRelease
{
    public static bool Ready { get; internal set; }
}
