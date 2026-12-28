using ArgoBooks.Core.Data;
using ArgoBooks.Localization;

namespace ArgoBooks.Data;

/// <summary>A GST unit as the product window lists it: "NOS · Numbers".</summary>
public sealed record GstUnitOption(string Code, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The GST units for a drop-down, each with its code and plain name in the current language.</summary>
public static class GstUnitOptions
{
    public static IReadOnlyList<GstUnitOption> All() =>
        GstUnits.All.Select(u => new GstUnitOption(u.Code, $"{u.Code} · {u.Name.Translate()}")).ToList();

    /// <summary>The option for a saved code from a list made by <see cref="All"/>, or null when the code is not a GST unit.</summary>
    public static GstUnitOption? For(IEnumerable<GstUnitOption> options, string? code) =>
        GstUnits.ByCode(code) is { } unit ? options.FirstOrDefault(o => o.Code == unit.Code) : null;
}
