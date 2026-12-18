namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Hawaii income tax withholding.</summary>
public sealed class HiWithholding : IUsStateWithholding
{
    public string State => "HI";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Hawaii withholding is not built yet.");
}
