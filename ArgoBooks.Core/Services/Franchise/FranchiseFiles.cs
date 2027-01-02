using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Models.Franchise;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>A franchise file that could not be opened, with a message meant for the person.</summary>
public sealed class FranchiseFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What a franchise file says about itself before it is opened: which system, which location and, for a report, which month.</summary>
public sealed record FranchiseFileHeader(string TemplateId, int Location, DateTime? Month);

/// <summary>Reads and writes a location's template and a month's report, sealed with AES-256-GCM so a changed file is refused and a report opens only with its location's key.</summary>
public static class FranchiseFiles
{
    public const string TemplateExtension = ".argotemplate";
    public const string ReportExtension = ".argoreport";

    private static readonly byte[] Magic = "ARGOFRN1"u8.ToArray();
    private const byte TemplateKind = 1;
    private const byte ReportKind = 2;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    // The template file carries the report key it hands to the location, so it is sealed with a key made from the file's own header: it opens only in Argo Books and refuses any change.
    private static readonly byte[] TemplateSalt = "argo-books-franchise-template-v1"u8.ToArray();
    private static readonly byte[] ReportInfo = "argo-books-franchise-report-v1"u8.ToArray();

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static string TemplateFileName(FranchiseTemplate template, FranchiseLocation location) =>
        $"{Slug(template.SystemName)}-{location.Number}-{Slug(location.Name)}{TemplateExtension}";

    public static string ReportFileName(MonthlyReport report) => $"report-{report.Location}-{report.Month:yyyy-MM}{ReportExtension}";

    public static void WriteTemplate(string path, TemplateHandOut handOut) => File.WriteAllBytes(path, SealTemplate(handOut));

    public static TemplateHandOut ReadTemplate(string path) => OpenTemplate(ReadAll(path));

    public static byte[] SealTemplate(TemplateHandOut handOut)
    {
        var header = new FranchiseFileHeader(handOut.Template.Id, handOut.Location.Number, null);
        return Seal(TemplateKind, header, TemplateKey(header), handOut);
    }

    public static TemplateHandOut OpenTemplate(byte[] file)
    {
        var (kind, header, headerBytes, body) = Split(file);
        if (kind != TemplateKind)
            throw new FranchiseFileException("This is not a franchise template. Open the .argotemplate file head office sent you.");
        var handOut = Open<TemplateHandOut>(body, headerBytes, kind, TemplateKey(header));
        if (handOut.Template.Id != header.TemplateId || handOut.Location.Number != header.Location)
            throw new FranchiseFileException("This template file was changed after head office made it. Ask head office to send it again.");
        return handOut;
    }

    /// <summary>Writes the report sealed with the location's key.</summary>
    public static void WriteReport(string path, MonthlyReport report, string reportKey) => File.WriteAllBytes(path, SealReport(report, reportKey));

    public static byte[] SealReport(MonthlyReport report, string reportKey) =>
        Seal(ReportKind, new FranchiseFileHeader(report.TemplateId, report.Location, report.Month), ReportKey(reportKey), report);

    /// <summary>What a report file says it is, read without its key, so head office knows whose key opens it.</summary>
    public static FranchiseFileHeader PeekReport(byte[] file)
    {
        var (kind, header, _, _) = Split(file);
        return kind == ReportKind ? header : throw new FranchiseFileException("This is not a monthly report. Add the .argoreport file the location sent.");
    }

    /// <summary>Opens a report with the key of the location it says it is from, and checks it is the month and location it says.</summary>
    public static MonthlyReport OpenReport(byte[] file, string reportKey)
    {
        var (kind, header, headerBytes, body) = Split(file);
        if (kind != ReportKind)
            throw new FranchiseFileException("This is not a monthly report. Add the .argoreport file the location sent.");
        var report = Open<MonthlyReport>(body, headerBytes, kind, ReportKey(reportKey),
            "This report was not locked with this location's key. Ask the location to send it again from the template you handed it.");
        if (report.Location != header.Location || report.TemplateId != header.TemplateId || report.Month != header.Month)
            throw new FranchiseFileException("This report file was changed after the location sent it. Ask the location to send it again.");
        return report;
    }

    private static byte[] Seal<T>(byte kind, FranchiseFileHeader header, byte[] key, T value)
    {
        var headerBytes = JsonSerializer.SerializeToUtf8Bytes(header, Options);
        byte[] plain;
        using (var buffer = new MemoryStream())
        {
            using (var zip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
                JsonSerializer.Serialize(zip, value, Options);
            plain = buffer.ToArray();
        }

        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plain, cipher, tag, Associated(kind, headerBytes));

        using var output = new MemoryStream();
        output.Write(Magic);
        output.WriteByte(kind);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, headerBytes.Length);
        output.Write(length);
        output.Write(headerBytes);
        output.Write(nonce);
        output.Write(tag);
        output.Write(cipher);
        return output.ToArray();
    }

    private static (byte Kind, FranchiseFileHeader Header, byte[] HeaderBytes, byte[] Body) Split(byte[] file)
    {
        const string notFranchise = "This file is not a franchise template or report from Argo Books.";
        if (file.Length < Magic.Length + 5 || !file.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new FranchiseFileException(notFranchise);
        var kind = file[Magic.Length];
        var length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(Magic.Length + 1, 4));
        var start = Magic.Length + 5;
        if (length <= 0 || (long)start + length + NonceSize + TagSize > file.Length)
            throw new FranchiseFileException(notFranchise);
        var headerBytes = file.AsSpan(start, length).ToArray();
        FranchiseFileHeader? header;
        try
        {
            header = JsonSerializer.Deserialize<FranchiseFileHeader>(headerBytes, Options);
        }
        catch (JsonException ex)
        {
            throw new FranchiseFileException(notFranchise, ex);
        }
        if (header == null)
            throw new FranchiseFileException(notFranchise);
        return (kind, header, headerBytes, file[(start + length)..]);
    }

    private static T Open<T>(byte[] body, byte[] headerBytes, byte kind, byte[] key,
        string wrongKey = "This file was changed after it was made, or it is not from Argo Books. Ask for it to be sent again.")
    {
        var nonce = body.AsSpan(0, NonceSize);
        var tag = body.AsSpan(NonceSize, TagSize);
        var cipher = body.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain, Associated(kind, headerBytes));
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new FranchiseFileException(wrongKey, ex);
        }

        try
        {
            using var zip = new GZipStream(new MemoryStream(plain), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<T>(zip, Options) ?? throw new FranchiseFileException(wrongKey);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new FranchiseFileException(wrongKey, ex);
        }
    }

    private static byte[] Associated(byte kind, byte[] headerBytes) => [.. Magic, kind, .. headerBytes];

    private static byte[] TemplateKey(FranchiseFileHeader header) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes($"{header.TemplateId}:{header.Location}"), 32, TemplateSalt);

    private static byte[] ReportKey(string reportKey)
    {
        byte[] secret;
        try
        {
            secret = Convert.FromBase64String(reportKey);
        }
        catch (FormatException ex)
        {
            throw new FranchiseFileException("This location has no key for its reports. Hand it the template again.", ex);
        }
        if (secret.Length < 16)
            throw new FranchiseFileException("This location has no key for its reports. Hand it the template again.");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: ReportInfo);
    }

    private static byte[] ReadAll(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (IOException ex)
        {
            throw new FranchiseFileException("The file could not be read. Check it is not open elsewhere and try again.", ex);
        }
    }

    /// <summary>A new key for a location's reports: 32 random bytes, written as base64.</summary>
    public static string NewReportKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static string Slug(string text) =>
        string.Join("-", text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray())))
            .Trim('-');
}
