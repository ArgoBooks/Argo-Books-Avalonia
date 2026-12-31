using System.IO.Compression;
using System.Text.RegularExpressions;

namespace ArgoBooks.Core.EInvoicing.Croatian;

/// <summary>A KPD 2025 product code with its official Croatian and English names.</summary>
public sealed record KpdCode(string Code, string NameHr, string NameEn)
{
    public override string ToString() => Code;
}

/// <summary>
/// The KPD 2025 product classification every eRačun line carries (HR-BR-25), at its six-digit level,
/// from the Croatian Bureau of Statistics' KLASUS export published on data.gov.hr.
/// </summary>
public static partial class KpdCodes
{
    private static readonly Lazy<IReadOnlyList<KpdCode>> Codes = new(Load);
    private static readonly Lazy<Dictionary<string, KpdCode>> ByCode = new(() => Codes.Value.ToDictionary(c => c.Code));

    public static IReadOnlyList<KpdCode> All => Codes.Value;

    public static KpdCode? Find(string? code) => code != null && ByCode.Value.TryGetValue(code.Trim(), out var found) ? found : null;

    /// <summary>Whether a code has the form HR-CIUS accepts, six digits or more in groups of two such as 62.01.11.</summary>
    public static bool IsWellFormed(string? code) => code != null && Format().IsMatch(code.Trim());

    [GeneratedRegex(@"^\d{2}\.\d{2}\.\d{2}(\.\d+)*$")]
    private static partial Regex Format();

    private static IReadOnlyList<KpdCode> Load()
    {
        var assembly = typeof(KpdCodes).Assembly;
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(".kpd-2025.tsv.gz", StringComparison.Ordinal));
        if (name == null)
            return [];
        using var reader = new StreamReader(new GZipStream(assembly.GetManifestResourceStream(name)!, CompressionMode.Decompress));
        var codes = new List<KpdCode>();
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split('\t');
            if (parts.Length >= 3)
                codes.Add(new KpdCode(parts[0], parts[1], parts[2]));
        }
        return codes;
    }
}
