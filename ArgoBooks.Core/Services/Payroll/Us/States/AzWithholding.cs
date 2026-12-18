namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Arizona income tax withholding.</summary>
public sealed class AzWithholding : IUsStateWithholding
{
    public string State => "AZ";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Arizona withholding is not built yet.");
}
