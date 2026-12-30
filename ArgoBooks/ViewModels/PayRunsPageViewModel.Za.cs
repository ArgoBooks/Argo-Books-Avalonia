using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.ViewModels;

/// <summary>The Pay Runs page's South African parts, kept in their own file so that country's branch owns them.</summary>
public partial class PayRunsPageViewModel
{
    /// <summary>Sets the buttons', cards' and empty list's text for a South African company.</summary>
    private void ApplyZaText()
    {
    }

    /// <summary>The figures the upgrade teaser sits over for a South African company.</summary>
    private void PopulateZaSampleData()
    {
    }

    /// <summary>The cards for a South African company.</summary>
    private void UpdateZaStatistics(CompanyData data)
    {
    }
}

public partial class PayRunDisplayItem
{
    /// <summary>A South African run in the page's own style.</summary>
    private static PayRunDisplayItem FromZa(PayRun run, CompanyData? data) => Standard(run, data);
}
