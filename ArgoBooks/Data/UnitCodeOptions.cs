using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Localization;

namespace ArgoBooks.Data;

/// <summary>An e-invoice unit code as the product window lists it: "XBO · Bottle", with the SAT's own name for Mexico so search finds "Pieza" too.</summary>
public sealed record UnitCodeOption(string Code, string Label, string? OfficialName = null)
{
    public override string ToString() => Label;
}

/// <summary>The common e-invoice unit codes for a searchable list, each with its plain name in the current language.</summary>
public static class UnitCodeOptions
{
    public static IReadOnlyList<UnitCodeOption> All() =>
        UnitCodes.Common.Select(c => new UnitCodeOption(c, $"{c} · {UnitCodes.Name(c).Translate()}")).ToList();

    /// <summary>Every unit key in the SAT's c_ClaveUnidad: the common ones first with their plain names, then the rest with their official names.</summary>
    public static IReadOnlyList<UnitCodeOption> Mexico()
    {
        var common = UnitCodes.Common.Where(SatCatalogs.IsUnitKey).ToHashSet();
        return UnitCodes.Common.Where(common.Contains)
            .Select(c => new UnitCodeOption(c, $"{c} · {UnitCodes.Name(c).Translate()}", SatCatalogs.UnitKeyName(c)))
            .Concat(SatCatalogs.UnitKeys.Where(k => !common.Contains(k.Code)).Select(k => new UnitCodeOption(k.Code, $"{k.Code} · {k.Name}", k.Name)))
            .ToList();
    }
}
