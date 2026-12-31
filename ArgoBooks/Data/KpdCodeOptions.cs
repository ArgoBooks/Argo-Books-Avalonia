using ArgoBooks.Core.EInvoicing.Croatian;

namespace ArgoBooks.Data;

/// <summary>A KPD 2025 code as the product window offers it, with its code and official name.</summary>
public sealed record KpdCodeOption(string Code, string Label)
{
    /// <summary>Every six-digit KPD code, named in Croatian when the app is in Croatian and in English otherwise.</summary>
    public static IReadOnlyList<KpdCodeOption> All()
    {
        var croatian = ArgoBooks.Services.LanguageService.Instance.CurrentLanguage == "Croatian";
        return KpdCodes.All.Select(c => new KpdCodeOption(c.Code, $"{c.Code} · {(croatian ? c.NameHr : c.NameEn)}")).ToList();
    }

    public override string ToString() => Label;
}
