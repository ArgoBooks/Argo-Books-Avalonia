namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Every local tax class, one for each state whose towns, counties or districts tax wages.</summary>
public sealed class UsLocalTaxRegistry : IUsLocalTaxSource
{
    public static IReadOnlyList<IUsLocalTax> All { get; } =
    [
        new AlLocalTax(),
        new CoLocalTax(),
        new DeLocalTax(),
        new InLocalTax(),
        new KyLocalTax(),
        new MdLocalTax(),
        new MiLocalTax(),
        new MoLocalTax(),
        new NyLocalTax(),
        new OhLocalTax(),
        new OrLocalTax(),
        new PaLocalTax(),
        new WvLocalTax(),
    ];

    public IUsLocalTax? For(string state) =>
        All.FirstOrDefault(l => string.Equals(l.State, state?.Trim(), StringComparison.OrdinalIgnoreCase));
}
