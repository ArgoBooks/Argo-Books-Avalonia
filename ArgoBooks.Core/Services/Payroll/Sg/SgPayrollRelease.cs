namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Whether Singapore payroll is finished, so Singapore companies get it instead of Canada's.</summary>
public static class SgPayrollRelease
{
    public static bool Ready { get; internal set; } = true;
}
