namespace ArgoBooks.ViewModels;

/// <summary>A line of an amount list such as the final settlement, where a total is set apart and a deduction is greyed.</summary>
public sealed class IndiaAmountLine
{
    public required string Name { get; init; }

    public required string Amount { get; init; }

    public bool IsTotal { get; init; }

    public bool IsDeduction { get; init; }

    public bool IsPlain => !IsTotal && !IsDeduction;
}
