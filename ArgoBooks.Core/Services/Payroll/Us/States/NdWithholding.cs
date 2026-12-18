namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>North Dakota income tax withholding.</summary>
public sealed class NdWithholding : IUsStateWithholding
{
    public string State => "ND";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("North Dakota withholding is not built yet.");
}
