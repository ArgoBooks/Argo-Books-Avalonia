using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.ViewModels;

/// <summary>The Employees page's Singapore parts, kept in their own file so that country's branch owns them.</summary>
public partial class EmployeesPageViewModel
{
    /// <summary>Sets the region column's label and the empty list's message for a Singapore company.</summary>
    private void ApplySgText()
    {
    }

    /// <summary>What active Singapore employees are paid in a month, as the card shows it.</summary>
    private string SgMonthlyPayroll(CompanyData? data) => string.Empty;

    /// <summary>The name shown for a Singapore employee's region code.</summary>
    private string SgRegionName(string code) => code;
}

public partial class EmployeeDisplayItem
{
    /// <summary>A row for a Singapore company.</summary>
    public static EmployeeDisplayItem ForSg(Employee e, string region, DateTime today) => From(e, region);
}
