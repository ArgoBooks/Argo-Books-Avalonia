using ArgoBooks.Core.Models.Payroll.Us;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>One tax's year-to-date boxes on the US "Earlier this year" tab.</summary>
/// <param name="employerOnly">True when only the employer pays the tax, so the one paid box holds the employer's share.</param>
/// <param name="hasEmployerShare">True when both sides pay, such as a state's paid leave program, so the row has a box for each share.</param>
public partial class EarlierTaxRow(string code, string label, string taxableWages, string withheld, string employer = "",
    bool employerOnly = false, bool hasEmployerShare = false) : ObservableObject
{
    public string Code { get; } = code;

    public string Label { get; } = label;

    public bool EmployerOnly { get; } = employerOnly;

    public bool HasEmployerShare { get; } = hasEmployerShare;

    [ObservableProperty]
    private string _taxableWages = taxableWages;

    [ObservableProperty]
    private string _withheld = withheld;

    [ObservableProperty]
    private string _employer = employer;
}

/// <summary>One deduction's year-to-date box on the US "Earlier this year" tab.</summary>
public partial class EarlierDeductionRow(UsDeductionKind kind, string label, string amount) : ObservableObject
{
    public UsDeductionKind Kind { get; } = kind;

    public string Label { get; } = label;

    [ObservableProperty]
    private string _amount = amount;
}
