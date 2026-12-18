namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Oregon income tax withholding.</summary>
public sealed class OrWithholding : IUsStateWithholding
{
    public string State => "OR";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Oregon withholding is not built yet.");
}
