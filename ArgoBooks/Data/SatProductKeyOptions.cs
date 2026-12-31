using ArgoBooks.Core.EInvoicing.Mexican;

namespace ArgoBooks.Data;

/// <summary>A SAT product or service key as the product window offers it, with its code and official name.</summary>
public sealed record SatProductKeyOption(string Code, string Label)
{
    public static IReadOnlyList<SatProductKeyOption> All() =>
        SatCatalogs.ProductKeys.Select(k => new SatProductKeyOption(k.Code, $"{k.Code} · {k.Name}")).ToList();

    public override string ToString() => Label;
}
