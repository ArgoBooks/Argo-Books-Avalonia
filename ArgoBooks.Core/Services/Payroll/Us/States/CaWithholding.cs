namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>California income tax withholding.</summary>
public sealed class CaWithholding : IUsStateWithholding
{
    public string State => "CA";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("California withholding is not built yet.");
}
