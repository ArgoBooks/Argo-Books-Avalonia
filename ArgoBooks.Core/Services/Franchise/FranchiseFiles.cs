using System.IO.Compression;
using System.Text.Json;
using ArgoBooks.Core.Models.Franchise;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>Reads and writes the files that travel between head office and a location: a location's template, and a month's report.</summary>
public static class FranchiseFiles
{
    public const string TemplateExtension = ".argotemplate";
    public const string ReportExtension = ".argoreport";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static string TemplateFileName(FranchiseTemplate template, FranchiseLocation location) =>
        $"{Slug(template.SystemName)}-{location.Number}-{Slug(location.Name)}{TemplateExtension}";

    public static string ReportFileName(MonthlyReport report) => $"report-{report.Location}-{report.Month:yyyy-MM}{ReportExtension}";

    public static void WriteTemplate(string path, TemplateHandOut handOut) => Write(path, handOut);

    public static TemplateHandOut ReadTemplate(string path) =>
        Read<TemplateHandOut>(path) ?? throw new InvalidDataException("The file holds no franchise template.");

    public static void WriteReport(string path, MonthlyReport report) => Write(path, report);

    public static MonthlyReport ReadReport(string path) =>
        Read<MonthlyReport>(path) ?? throw new InvalidDataException("The file holds no monthly report.");

    private static void Write<T>(string path, T value)
    {
        using var file = File.Create(path);
        using var zip = new GZipStream(file, CompressionLevel.Optimal);
        JsonSerializer.Serialize(zip, value, Options);
    }

    private static T? Read<T>(string path)
    {
        using var file = File.OpenRead(path);
        using var zip = new GZipStream(file, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<T>(zip, Options);
    }

    private static string Slug(string text) =>
        string.Join("-", text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray())))
            .Trim('-');
}
