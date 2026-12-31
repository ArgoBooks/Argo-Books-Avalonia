using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Localization;

namespace ArgoBooks.Data;

/// <summary>An e-invoice unit code as the product window lists it: "XBO · Bottle".</summary>
public sealed record UnitCodeOption(string Code, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The common e-invoice unit codes for a searchable list, each with its plain name in the current language.</summary>
public static class UnitCodeOptions
{
    public static IReadOnlyList<UnitCodeOption> All() =>
        UnitCodes.Common.Select(c => new UnitCodeOption(c, $"{c} · {UnitCodes.Name(c).Translate()}")).ToList();
}
