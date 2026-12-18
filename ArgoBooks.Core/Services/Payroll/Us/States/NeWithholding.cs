namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Nebraska income tax withholding.</summary>
public sealed class NeWithholding : IUsStateWithholding
{
    public string State => "NE";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Nebraska withholding is not built yet.");
}
