using ArgoBooks.Core.Data;

namespace ArgoBooks.Services;

/// <summary>Reads the signature picture a nonprofit's receipts and reports print, which is kept with the company file.</summary>
public static class NonprofitSignature
{
    /// <summary>The name the uploaded signature is kept under in the company file.</summary>
    public const string FileName = "nonprofit-signature.png";

    /// <summary>The widest the kept picture is, which prints sharply at the size receipts show it.</summary>
    public const int MaxDimension = 900;

    public static byte[]? Load(CompanyData data) =>
        data.Settings.Company.Nonprofit?.SignatureFileName is { } name && App.CompanyManager?.CompanyFilePath(name) is { } path
            ? File.ReadAllBytes(path)
            : null;
}
