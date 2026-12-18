namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>District of Columbia income tax withholding.</summary>
public sealed class DcWithholding : IUsStateWithholding
{
    public string State => "DC";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("District of Columbia withholding is not built yet.");
}
