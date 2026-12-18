namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Massachusetts income tax withholding.</summary>
public sealed class MaWithholding : IUsStateWithholding
{
    public string State => "MA";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Massachusetts withholding is not built yet.");
}
