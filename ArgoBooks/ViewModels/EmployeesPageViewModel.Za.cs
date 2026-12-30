using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.ViewModels;

/// <summary>The Employees page's South African parts, kept in their own file so that country's branch owns them.</summary>
public partial class EmployeesPageViewModel
{
    /// <summary>Sets the region column's label and the empty list's message for a South African company.</summary>
    private void ApplyZaText()
    {
    }

    /// <summary>What active South African employees are paid in a month, as the card shows it.</summary>
    private string ZaMonthlyPayroll(CompanyData? data) => string.Empty;

    /// <summary>The name shown for a South African employee's region code.</summary>
    private string ZaRegionName(string code) => code;
}

public partial class EmployeeDisplayItem
{
    /// <summary>A row for a South African company.</summary>
    public static EmployeeDisplayItem ForZa(Employee e, string region, DateTime today) => From(e, region);
}
