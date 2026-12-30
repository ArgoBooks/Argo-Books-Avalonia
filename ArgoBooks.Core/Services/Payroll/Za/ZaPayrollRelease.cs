namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Whether South African payroll is finished, so South African companies get it instead of Canada's.</summary>
public static class ZaPayrollRelease
{
    public static bool Ready { get; internal set; } = true;
}
