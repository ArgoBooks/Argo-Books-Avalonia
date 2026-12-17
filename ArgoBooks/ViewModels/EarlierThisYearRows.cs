using ArgoBooks.Core.Models.Payroll.Us;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>One tax's year-to-date boxes on the US "Earlier this year" tab.</summary>
public partial class EarlierTaxRow(string code, string label, string taxableWages, string withheld) : ObservableObject
{
    public string Code { get; } = code;

    public string Label { get; } = label;

    [ObservableProperty]
    private string _taxableWages = taxableWages;

    [ObservableProperty]
    private string _withheld = withheld;
}

/// <summary>One deduction's year-to-date box on the US "Earlier this year" tab.</summary>
public partial class EarlierDeductionRow(UsDeductionKind kind, string label, string amount) : ObservableObject
{
    public UsDeductionKind Kind { get; } = kind;

    public string Label { get; } = label;

    [ObservableProperty]
    private string _amount = amount;
}
