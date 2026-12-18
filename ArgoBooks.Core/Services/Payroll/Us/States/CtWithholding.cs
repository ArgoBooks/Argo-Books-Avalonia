namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Connecticut income tax withholding.</summary>
public sealed class CtWithholding : IUsStateWithholding
{
    public string State => "CT";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Connecticut withholding is not built yet.");
}
