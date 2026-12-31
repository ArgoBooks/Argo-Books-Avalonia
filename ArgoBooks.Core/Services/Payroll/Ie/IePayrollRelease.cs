namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Whether Irish payroll is finished, so Irish companies get it instead of Canada's.</summary>
public static class IePayrollRelease
{
    public static bool Ready { get; internal set; } = false;
}
