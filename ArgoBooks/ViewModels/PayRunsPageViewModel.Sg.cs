using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.ViewModels;

/// <summary>The Pay Runs page's Singapore parts, kept in their own file so that country's branch owns them.</summary>
public partial class PayRunsPageViewModel
{
    /// <summary>Sets the buttons', cards' and empty list's text for a Singapore company.</summary>
    private void ApplySgText()
    {
    }

    /// <summary>The figures the upgrade teaser sits over for a Singapore company.</summary>
    private void PopulateSgSampleData()
    {
    }

    /// <summary>The cards for a Singapore company.</summary>
    private void UpdateSgStatistics(CompanyData data)
    {
    }
}

public partial class PayRunDisplayItem
{
    /// <summary>A Singapore run in the page's own style.</summary>
    private static PayRunDisplayItem FromSg(PayRun run, CompanyData? data) => Standard(run, data);
}
